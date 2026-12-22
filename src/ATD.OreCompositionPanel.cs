// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
//
// Unofficial mod for Captain of Industry. Captain of Industry, MaFi Games, and
// related trademarks, code, and assets belong to MaFi Games. This repository is
// intended to contain only original mod code/configuration; if MaFi Games material
// is included by mistake, I intend to correct it promptly upon discovery or notice.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Mafi;
using System.Runtime.CompilerServices;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Buildings.Towers;
using Mafi.Core.Entities;
using Mafi.Core.Products;
using Mafi.Core.Terrain.Designation;
using Mafi.Core.Vehicles.Excavators;
using Mafi.Localization;
using Mafi.Base;
using Mafi.Unity.UiToolkit;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;
using Mafi.Unity.Ui.Library;
using Row = Mafi.Unity.UiToolkit.Library.Row;

namespace AutoTerrainDesignations
{
    /// <summary>
    /// Reads ore resources from a mine tower's current ManagedDesignations and
    /// displays a collapsible breakdown panel in the inspector. Independent of the
    /// scan-and-place feature -- works with any designations managed by the tower.
    /// </summary>
    internal static class OreCompositionPanel
    {
        private static TerrainDesignationsManager? s_manager;
        private static readonly Dictionary<object, View> s_views = new();
        private static ConditionalWeakTable<IAreaManagingTower, Cache> s_cache = new();
        private static IEntitiesManager? s_entities;
        private static readonly Queue<MineTower> s_background = new();
        private static float s_nextSweep;
        private static int s_frame = -1;
        private static View? s_requested;

        internal static void Initialize(TerrainDesignationsManager? manager, IEntitiesManager entities)
        {
            Dispose();
            s_manager = manager;
            if (manager == null) return;
            s_entities = entities;
            manager.DesignationAdded.AddNonSaveable(s_views, Changed);
            manager.DesignationRemoved.AddNonSaveable(s_views, Changed);
            manager.DesignationUpdated.AddNonSaveable(s_views, Changed);
            manager.DesignationManagedTowersChanged.AddNonSaveable(s_views, Changed);
        }

        private static void Changed(TerrainDesignation designation)
        {
            // Coverage can be assigned after DesignationAdded. A tower that
            // just lost coverage is also caught by its managed count.
            foreach (var tower in designation.ManagedByTowers)
                if (s_cache.TryGetValue(tower, out var cache)) cache.Invalidate();
        }

        internal static void Dispose()
        {
            if (s_manager != null)
            {
                s_manager.DesignationAdded.RemoveNonSaveable(s_views, Changed);
                s_manager.DesignationRemoved.RemoveNonSaveable(s_views, Changed);
                s_manager.DesignationUpdated.RemoveNonSaveable(s_views, Changed);
                s_manager.DesignationManagedTowersChanged.RemoveNonSaveable(s_views, Changed);
                s_manager = null;
            }
            s_views.Clear();
            s_cache = new();
            s_entities = null;
            s_background.Clear();
            s_requested = null;
            s_nextSweep = 0;
            s_frame = -1;
        }

        internal static void ResetContent(object inspector)
        {
            if (s_views.TryGetValue(inspector, out var view)) view.Reset();
        }

        internal static void Update(Mafi.Core.GameTime _)
        {
            if (s_frame == UnityEngine.Time.frameCount) return;
            s_frame = UnityEngine.Time.frameCount;
            float now = UnityEngine.Time.realtimeSinceStartup;
            s_requested = null;
            foreach (var entry in s_views)
            {
                if (entry.Key is Mafi.Unity.Ui.IEntityInspector inspector && !inspector.IsActive) continue;
                var view = entry.Value;
                try { view.Tick(now); }
                catch (Exception ex) { view.Fail(ex); }
            }
            // Only one tower gets CPU time this frame. Its iterator belongs to
            // the tower, so opening either inspector promotes work in place.
            if (s_requested is View active)
            {
                try { active.Advance(now); }
                catch (Exception ex) { active.Fail(ex); }
                return;
            }
            try { WarmNextTower(now); }
            catch (Exception ex)
            {
                Log.Warning($"[ATD] Background ore forecast: {ex}");
                if (s_background.Count > 0) s_cache.GetOrCreateValue(s_background.Dequeue()).Cancel();
                s_nextSweep = now + 10;
            }
        }

        private static void WarmNextTower(float now)
        {
            if (s_entities == null) return;
            if (s_background.Count == 0)
            {
                if (now < s_nextSweep) return;
                s_nextSweep = now + 5;
                var refresh = new List<MineTower>();
                foreach (var tower in s_entities.GetAllEntitiesOfType<MineTower>())
                {
                    if (tower.IsDestroyed) continue;
                    var cache = s_cache.GetOrCreateValue(tower);
                    if (cache.Result == null) s_background.Enqueue(tower);
                    else if (cache.NeedsBackground(now)) refresh.Add(tower);
                }
                foreach (var tower in refresh) s_background.Enqueue(tower);
            }
            while (s_background.Count > 0)
            {
                var tower = s_background.Peek();
                if (!tower.IsDestroyed)
                {
                    var cache = s_cache.GetOrCreateValue(tower);
                    if (cache.NeedsBackground(now))
                    {
                        cache.Advance(tower, now, urgent: false);
                        if (cache.Scan == null) s_background.Dequeue();
                        return;
                    }
                }
                s_background.Dequeue();
            }
        }

        internal static void Inject(Column mainBody, PropertyInfo entityProp, object inspector)
            => mainBody.InsertAt(1, Build(() => entityProp.GetValue(inspector) as IAreaManagingTower, inspector));

        internal static PanelWithHeader Build(Func<IAreaManagingTower?> getTower, object key,
            Func<Excavator?>? getExcavator = null)
        {
            var view = new View(getTower, getExcavator);
            s_views[key] = view;
            return view.Panel;
        }

        private enum Stage { Complete, Estimate, DirectOnly }

        private sealed class Cache
        {
            public OreForecast? Result;
            public float Due;
            public System.Collections.IEnumerator? Scan { get; private set; }
            private int m_changes;
            private int m_revision;
            private OreForecast? m_pending;
            private float m_backgroundDue;
            private int m_count;
            private bool m_refine;

            public bool NeedsBackground(float now) => Scan != null || Result == null || now >= m_backgroundDue;

            public void Invalidate() => System.Threading.Interlocked.Increment(ref m_changes);

            private bool LayoutChanged(IAreaManagingTower tower) => m_count != tower.ManagedDesignations.Count
                || m_revision != System.Threading.Volatile.Read(ref m_changes);

            public bool NeedsScan(IAreaManagingTower tower, float now) =>
                Scan != null || Result == null || now >= Due || LayoutChanged(tower)
                || (AutoTerrainDesignationsMod.IncludeLandslides && Result.Expected == null);

            public OreMix? Display(bool slides, out Stage stage)
            {
                if (m_pending?.Estimate is OreMix estimate)
                {
                    stage = Stage.Estimate;
                    return estimate;
                }
                var direct = m_pending?.Direct ?? Result?.Direct;
                // Keep the last complete forecast during routine polling. A
                // user edit or explicit rescan should show new quantities early.
                bool refining = slides && direct != null
                    && (Result?.Expected == null || (m_refine && m_pending?.Direct != null));
                stage = refining ? Stage.DirectOnly : Stage.Complete;
                return slides && !refining ? Result?.Expected : direct;
            }

            public void Cancel()
            {
                Scan = null;
                m_pending = null;
            }

            public void Advance(IAreaManagingTower tower, float now, bool urgent)
            {
                bool slides = AutoTerrainDesignationsMod.IncludeLandslides;
                bool changed = LayoutChanged(tower);
                if (changed) Cancel();
                if (Scan == null)
                {
                    m_refine = changed || Due == 0;
                    m_count = tower.ManagedDesignations.Count;
                    m_revision = System.Threading.Volatile.Read(ref m_changes);
                    m_pending = new OreForecast();
                    Scan = AutoDepthDesignation.ScanOre(tower, m_pending, slides, preview: urgent && m_refine);
                }
                // Visible refreshes get the same two short slices as a first
                // visit. Background towers still advance one slice per frame.
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                while ((slides || m_pending!.Direct == null) && Scan.MoveNext())
                {
                    if (!urgent || System.Diagnostics.Stopwatch.GetTimestamp() - start
                        >= System.Diagnostics.Stopwatch.Frequency * 5 / 2000) return;
                    urgent = false;
                }
                Result = m_pending;
                Cancel();
                Due = now + 10;
                m_backgroundDue = now + 120;
            }
        }

        private sealed class View
        {
            internal readonly PanelWithHeader Panel = new PanelWithHeader()
                .Title(AtdLocalization.OreTitle, AtdLocalization.PanelTip(AtdLocalization.OreDescription));
            private readonly Func<IAreaManagingTower?> m_tower;
            private readonly Func<Excavator?>? m_excavator;
            private readonly Column m_content = new Column(2.pt()).AlignSelfStretch();
            private readonly Toggle m_toggle;
            private readonly ButtonIcon m_refresh;
            private IAreaManagingTower? m_current;
            private Cache? m_cache;
            private OreMix? m_shown;
            private (double Rate, int Missing) m_rates;
            private bool? m_busy;
            private Stage m_stage;
            private float m_retry;

            internal View(Func<IAreaManagingTower?> tower, Func<Excavator?>? excavator)
            {
                m_tower = tower;
                m_excavator = excavator;
                Panel.Collapsed(AutoTerrainDesignationsMod.OreCompositionPanelCollapsed);
                Panel.Header.OnClick((Action)(() =>
                {
                    Panel.Collapsed(!Panel.IsCollapsed);
                    if (m_current != null && excavator == null)
                        AutoDepthDesignation.SetTowerOreCompositionPanelCollapsed(m_current, Panel.IsCollapsed);
                }));
                m_toggle = new Toggle(standalone: true).Label(AtdLocalization.OreSlides)
                    .Value(AutoTerrainDesignationsMod.IncludeLandslides)
                    .Tooltip(AtdLocalization.Tip(AtdLocalization.OreSlidesTip))
                    .OnValueChanged(value =>
                    {
                        if (AutoDepthDesignation.SaveLandslidePreference(value))
                            AutoTerrainDesignationsMod.IncludeLandslides = value;
                    });
                m_refresh = new ButtonIcon(Button.General, "Assets/Unity/UserInterface/General/Repeat.svg",
                    (Action)(() => { m_retry = 0; if (m_cache != null) m_cache.Due = 0; }));
                Panel.Header.Add(m_refresh.Compact().IconSize(14.px()).MarginLeft(4.pt()));
                // Keep the centering transform independent of the toggle's pressed style.
                var togglePosition = new Column().AbsolutePositionMiddle(right: 6.pt());
                togglePosition.Add(m_toggle);
                Panel.Header.Add(togglePosition);
                Panel.BodyAdd(m_content);
                if (excavator != null) Panel.Hide();
            }

            internal void Reset()
            {
                m_shown = null;
            }

            internal void Fail(Exception ex)
            {
                Log.Warning($"[ATD] Ore forecast: {ex}");
                ShowStage(Stage.Complete);
                m_retry = UnityEngine.Time.realtimeSinceStartup + 10;
                if (m_cache != null)
                {
                    m_cache.Cancel();
                    m_cache.Due = m_retry;
                }
                m_refresh.Enabled(true);
                m_busy = null;
                m_content.Clear();
                m_content.Add(new Label(AtdLocalization.OreFailed));
                m_shown = null;
            }

            internal void Advance(float now) => m_cache!.Advance(m_current!, now, urgent: true);

            private void ShowStage(Stage stage)
            {
                if (stage == m_stage) return;
                m_stage = stage;
                var title = stage switch
                {
                    Stage.Estimate => AtdLocalization.OreEstimate,
                    Stage.DirectOnly => AtdLocalization.OreDirectOnly,
                    _ => AtdLocalization.OreTitle
                };
                Panel.Title(title, AtdLocalization.PanelTip(AtdLocalization.OreDescription));
            }

            internal void Tick(float now)
            {
                var root = Panel.RootElement;
                if (root.panel == null || root.parent == null || now < m_retry) return;
                for (var p = root.parent; p != null; p = p.parent)
                    if (p.resolvedStyle.display == UnityEngine.UIElements.DisplayStyle.None || !p.visible) return;
                var tower = m_tower();
                if (m_excavator != null && Panel.IsVisible() != (tower != null))
                    Panel.SetVisible(tower != null);
                if (tower != m_current)
                {
                    m_current = tower;
                    m_cache = tower == null ? null : s_cache.GetOrCreateValue(tower);
                    m_shown = null;
                    m_content.Clear();
                    if (tower != null && m_excavator == null)
                        Panel.Collapsed(AutoDepthDesignation.GetTowerOreCompositionPanelCollapsed(tower));
                }
                if (tower == null || m_cache == null) return;
                bool slides = AutoTerrainDesignationsMod.IncludeLandslides;
                if (m_toggle.GetValue() != slides) m_toggle.Value(slides);
                if (Panel.IsCollapsed)
                {
                    ShowStage(Stage.Complete);
                    return;
                }
                bool busy = m_cache.NeedsScan(tower, now);
                if (busy && (s_requested == null || (m_cache.Result == null && s_requested.m_cache?.Result != null)))
                    s_requested = this;
                if (busy != m_busy)
                {
                    m_busy = busy;
                    m_refresh.Enabled(!busy).Tooltip(AtdLocalization.Tip(busy ? AtdLocalization.OreScanning : AtdLocalization.OreScanTip));
                }
                var mix = m_cache.Display(slides, out var stage);
                ShowStage(stage);
                if (mix == null)
                {
                    if (m_content.RootElement.childCount == 0)
                        PopulatePlaceholder(m_content, tower, m_excavator == null, loading: true);
                    return;
                }
                var rates = ExcavationRate.For(mix, tower as MineTower, m_excavator?.Invoke());
                if (mix == m_shown && rates.Equals(m_rates)) return;
                PopulateContent(m_content, tower, mix.Products, m_excavator == null, rates);
                m_shown = mix;
                m_rates = rates;
            }
        }

        private const int VisibleCards = 3;
        private const int ScrollSpace = 22;
        private const int MetricFontSize = 13;
        private const int FooterHeight = 24;

        // Reserve the same footprint before the product count is known. A tower
        // also needs one compact priority button and the gap above it.
        private static Px CardHeight(bool priorities) => (136 + (priorities ? 36 : 0)).px();

        private static Row CreateRow(bool priorities, bool scrolling = false) =>
            new Row().Gap(2.pt()).AlignItemsStretch().AlignSelfStretch()
                .Height(CardHeight(priorities) - (scrolling ? ScrollSpace : 0).px());

        private static Column CreateCard()
        {
            var card = new Column().MinWidth(115.px()).FlexGrow(1f).OverflowHidden()
                .PaddingLeftRight(6.pt()).JustifyItemsCenter().Gap(2.pt());
            card.Add(new UiComponent().Class(Cls.panelBg).BackgroundTint(new ColorRgba(0, 0, 0, 96))
                .FixRepeatedBgForPanel().AbsolutePositionFillParent());
            card.Border(1.px(), Theme.BorderColor, 8);
            return card;
        }

        private static Row CreateTrack() => new Row().AlignSelfStretch().Height(10.px())
            .AlignItemsStretch().Background(Theme.BackgroundPanelLike);

        private static void PopulatePlaceholder(Column col, IAreaManagingTower tower, bool isTower, bool loading)
        {
            if (tower.ManagedDesignations.Count == 0)
            {
                col.Add(new Label(AtdLocalization.OreNoMinableDesig));
                return;
            }

            bool priorities = isTower && tower is MineTower;
            if (!loading)
            {
                var height = CardHeight(priorities) + (priorities ? FooterHeight.px() + 2.pt() : 0.px());
                col.Add(new Label(AtdLocalization.OreNoMinableDesig).Height(height).TextCenterMiddle());
                return;
            }

            var row = CreateRow(priorities);
            for (int i = 0; i < VisibleCards; i++)
            {
                var card = CreateCard();
                var top = new Row().Gap(3.pt()).AlignItemsCenter();
                var tint = Theme.InactiveColor.SetA(48);
                top.Add(new UiComponent().Size(40.px()).Background(tint).BorderRadius(6));
                var lines = new Column(1.pt()).FlexGrow(1f);
                lines.Add(new UiComponent().Height(9.px()).Background(tint).BorderRadius(3));
                lines.Add(new UiComponent().Height(7.px()).Width(24.px()).Background(tint).BorderRadius(3));
                top.Add(lines);
                card.Add(top);
                card.Add(CreateTrack());
                card.Add(new Label(new LocStrFormatted("—")).FontSize(MetricFontSize).Color(Theme.InactiveColor));
                if (priorities) card.Add(new UiComponent().Height(28.px()));
                row.Add(card);
            }
            col.Add(row);
            if (priorities)
                col.Add(new Label(AtdLocalization.OreCalculating).Height(FooterHeight.px()).Color(Theme.InactiveColor));
        }

        private static void PopulateContent(Column col, IAreaManagingTower tower,
            Dictionary<LooseProductProto, float> quantityByProduct, bool isTower, (double Rate, int Missing) rates)
        {
            col.Clear();
            var mineTower = isTower ? tower as MineTower : null;
            var results = quantityByProduct
                .Select(kvp => (product: kvp.Key, qty: kvp.Value))
                .OrderByDescending(t => t.qty)
                .ToList();

            if (results.Count == 0)
            {
                PopulatePlaceholder(col, tower, isTower, loading: false);
                return;
            }

            float total = results.Sum(r => r.qty);
            LooseProductProto? selectedPriorityProduct = mineTower != null
                ? AutoDepthDesignation.GetTowerExcavatorPriority(mineTower) ?? GetCommonExcavatorMiningFocus(mineTower)
                : null;

            bool scrolling = results.Count > VisibleCards;
            var cardsRow = CreateRow(mineTower != null, scrolling);
            var priorityButtons = new List<(LooseProductProto Product, ButtonIcon Button, ColorRgba Color)>();

            void RefreshPriorityButtons()
            {
                foreach (var entry in priorityButtons)
                {
                    bool isSelected = entry.Product == selectedPriorityProduct;
                    entry.Button.Selected(isSelected);
                    string pName = $"<b><color=#{entry.Color.ToHexRgb()}>{entry.Product.Strings.Name.TranslatedString}</color></b>";
                    string tt = isSelected
                        ? string.Format(AtdLocalization.OrePrioritySelectedTipFmt.TranslatedString, pName)
                        : string.Format(AtdLocalization.OrePrioritySetTipFmt.TranslatedString, pName);
                    entry.Button.Tooltip(new LocStrFormatted(tt));
                }
            }

            foreach (var (product, thickness) in results)
            {
                float pct = total > 0f ? thickness / total * 100f : 0f;
                string name = product.Strings.Name.TranslatedString;
                var cardProduct = product;

                var card = CreateCard();

                // ResourcesVizColor is stored with low alpha (~40/255) for the 3D overlay;
                // force alpha=255 so the UI bar is fully opaque.
                // Rock, Dirt etc. have ResourcesVizColor=Empty (no 3D overlay color defined).
                ColorRgba barColor;
                if (product.Graphics is LooseProductProto.Gfx looseGfx && !looseGfx.ResourcesVizColor.IsEmpty)
                    barColor = looseGfx.ResourcesVizColor.SetA(255);
                else if (product.Id == Ids.Products.Dirt)
                    barColor = new ColorRgba(150, 95, 40); // earthy brown, pulled from Dirt icon
                else
                    barColor = Theme.InactiveColor;

                // Top row: icon + name/amount text
                var topRow = new Row().Gap(3.pt()).AlignItemsCenter();
                topRow.Add(new Icon(product, noTooltip: true).Size(40.px()));
                var textCol = new Column();
                textCol.Add(new Label(new LocStrFormatted(name)).FontSize(13).FontBold().NoTextWrap());
                textCol.Add(new Label(new LocStrFormatted(FormatAmount(thickness))).FontSize(12));
                topRow.Add(textCol);
                card.Add(topRow);

                var barTrack = CreateTrack();
                barTrack.Add(new UiComponent().FlexGrow(pct).Background(barColor));
                barTrack.Add(new UiComponent().FlexGrow(Math.Max(0f, 100f - pct)));
                card.Add(barTrack);

                var line = new Row().AlignSelfStretch().AlignItemsCenter().Gap(6.pt());
                line.Add(new Label(new LocStrFormatted(string.Format("{0:F1}%", pct)))
                    .FontSize(MetricFontSize).NoTextWrap().Color(Theme.InactiveColor).FlexGrow(1f));
                line.Add(new Label(new LocStrFormatted(FormatRate(rates.Rate * pct / 100)))
                    .FontSize(MetricFontSize).NoTextWrap().InfoIconPosition(Label.InfoIconPos.None)
                    .Tooltip(AtdLocalization.Tip(AtdLocalization.OreRateTip)));
                card.Add(line);

                if (mineTower != null)
                {
                    // Priority button - centered
                    var priorityBtn = new ButtonIcon(Button.General,
                        "Assets/Unity/UserInterface/General/Priority.svg",
                        (Action)delegate
                        {
                            bool clearFocus = selectedPriorityProduct == cardProduct;
                            if (clearFocus)
                            {
                                SetExcavatorMiningFocus(mineTower, null);
                                selectedPriorityProduct = null;
                            }
                            else
                            {
                                SetExcavatorMiningFocus(mineTower, cardProduct);
                                selectedPriorityProduct = cardProduct;
                            }

                            AutoDepthDesignation.SetTowerExcavatorPriority(mineTower, selectedPriorityProduct);

                            RefreshPriorityButtons();
                        })
                        .Toggleable()
                        .Selected(selectedPriorityProduct == cardProduct)
                        .Compact()
                        .IconSize(14.px())
                        .AlignSelfCenter()
                        .Tooltip(new LocStrFormatted(selectedPriorityProduct == cardProduct
                            ? string.Format(AtdLocalization.OrePrioritySelectedTipFmt.TranslatedString,
                                $"<b><color=#{barColor.ToHexRgb()}>{name}</color></b>")
                            : string.Format(AtdLocalization.OrePrioritySetTipFmt.TranslatedString,
                                $"<b><color=#{barColor.ToHexRgb()}>{name}</color></b>")));
                    priorityButtons.Add((cardProduct, priorityBtn, barColor));
                    card.Add(priorityBtn);
                }

                cardsRow.Add(card);
            }
            if (scrolling)
            {
                var cardsScroll = new ScrollRow().AlignSelfStretch().Height(CardHeight(mineTower != null));
                cardsScroll.ScrollerAuto().PreventResizeForScroller();
                cardsScroll.Add(cardsRow);
                col.Add(cardsScroll);
            }
            else
            {
                col.Add(cardsRow);
            }
            if (isTower && mineTower != null)
            {
                string totalText = FormatTotalRate(rates.Rate);
                col.Add(new Label(new LocStrFormatted(string.Format(AtdLocalization.OreTotal.TranslatedString, totalText))).Height(FooterHeight.px())
                    .Tooltip(AtdLocalization.Tip(AtdLocalization.OreRateTip)));
            }
            if (rates.Missing > 0)
                col.Add(new Label(new LocStrFormatted(string.Format(AtdLocalization.OreMissing.TranslatedString, rates.Missing))));
        }

        private static string FormatTotalRate(double rate)
        {
            if (double.IsNaN(rate)) return "—";
            if (rate < 1_000) return rate.ToString("0.#") + "/min";

            bool millions = rate >= 1_000_000;
            int unit = millions ? 1_000_000 : 1_000;
            int step = rate >= 100 * unit ? unit : rate >= 10 * unit ? unit / 10 : unit / 100;
            double truncated = Math.Floor(rate / step) * step / unit;
            return truncated.ToString("0.##") + (millions ? "M/min" : "k/min");
        }

        private static string FormatRate(double rate)
        {
            if (double.IsNaN(rate)) return "—";
            if (rate == 0) return "0/m";
            if (rate < 0.1) return "<0.1/m";
            return (rate >= 1000 ? FormatAmount((float)rate) : rate.ToString(rate >= 100 ? "F0" : "F1")) + "/m";
        }

        private static string FormatAmount(float value)
        {
            if (value >= 1_000_000f)
            {
                float v = value / 1_000_000f;
                string fmt = v >= 100f ? "F0" : v >= 10f ? "F1" : "F2";
                return v.ToString(fmt) + "M";
            }
            if (value >= 1_000f)
            {
                float v = value / 1_000f;
                string fmt = v >= 100f ? "F0" : v >= 10f ? "F1" : "F2";
                return v.ToString(fmt) + "k";
            }
            {
                string fmt = value >= 100f ? "F0" : value >= 10f ? "F1" : "F2";
                return value.ToString(fmt);
            }
        }

        /// <summary>
        /// Gets the common focus product if all assigned excavators prioritize the same ore,
        /// otherwise returns null (includes mixed priorities and None).
        /// </summary>
        private static LooseProductProto? GetCommonExcavatorMiningFocus(MineTower tower)
        {
            try
            {
                if (tower == null)
                    return null;

                var excavators = tower.AllAssignedExcavators;
                if (excavators == null || excavators.Count == 0)
                    return null;

                LooseProductProto? commonProduct = null;
                bool hasValue = false;

                foreach (var excavator in excavators)
                {
                    var prioritized = excavator.PrioritizedProduct;
                    if (!prioritized.HasValue)
                        return null;

                    if (!hasValue)
                    {
                        commonProduct = prioritized.Value;
                        hasValue = true;
                    }
                    else if (commonProduct != prioritized.Value)
                    {
                        return null;
                    }
                }

                return commonProduct;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Sets all excavators assigned to the tower to focus on mining the specified product.
        /// Passing null clears the focus (priority None).
        /// </summary>
        private static void SetExcavatorMiningFocus(MineTower tower, LooseProductProto? product)
        {
            try
            {
                if (tower == null)
                    return;

                AutoDepthDesignation.SetTowerExcavatorPriority(tower, product);

                var excavators = tower.AllAssignedExcavators;
                if (excavators == null || excavators.Count == 0)
                {
                    // Expected state: priority is stored and will be applied by ticker when excavators are assigned.
                    return;
                }

                foreach (var excavator in excavators)
                {
                    if (product != null)
                        excavator.SetPrioritizeProduct(Option.Some(product));
                    else
                        excavator.SetPrioritizeProduct(Option<LooseProductProto>.None);
                }

                if (product != null)
                    if (AtdDiagnostics.IsEnabled(AtdDiagnosticLevel.Info))
                        Log.Info($"[ATD] Set {excavators.Count} excavators to focus on {product.Strings.Name.TranslatedString}");
                else
                    if (AtdDiagnostics.IsEnabled(AtdDiagnosticLevel.Info))
                        Log.Info($"[ATD] Cleared mining focus for {excavators.Count} excavators");
            }
            catch (Exception ex)
            {
                Log.Warning($"[ATD] SetExcavatorMiningFocus EXCEPTION: {ex}");
            }
        }

    }
}
