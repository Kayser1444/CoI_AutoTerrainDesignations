using System;
using System.Collections.Generic;
using AutoTerrainDesignations.Access;
using AutoTerrainDesignations.Access.Worker;
using Mafi;
using Mafi.Localization;
using Mafi.Unity;
using Mafi.Unity.Ui;
using Mafi.Unity.UiToolkit;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;
using Mafi.Unity.UiToolkit.Library.FloatingPanel;
using UnityEngine;

namespace AutoTerrainDesignations
{
    public static partial class AutoDepthDesignation
    {
        // A dedicated floater keeps the decision available if another game
        // notification replaces the shared progress toast or the player hid it.
        private static NotificationToast? s_routePanel;
        private static AccessSearchExecutionOutcome? s_previewRoute;
        private static readonly List<Vector3> s_previewPath = new();
        private static readonly List<Vector3> s_previewWork = new();

        private static bool ShowAccessRoutePreview(ATDAccesswayManager manager,
            ATDAccesswayRequestHandle? handle)
        {
            if (s_uiRoot == null || handle?.Work is not ATDAccesswayCoroutineWork work
                || work.RouteReview is not AccessRouteReview review
                || review.Accepted != null
                || review.Displayed is not AccessSearchExecutionOutcome shown)
                return false;
            if (s_routePanel != null && ReferenceEquals(s_previewRoute, shown))
                return true;

            try
            {
                HideAccesswayManagerToast();
                if (s_routePanel == null)
                {
                    var panel = new NotificationToast();
                    s_uiRoot.AddFloatingComponent(panel);
                    s_routePanel = panel;
                }
                var title = AtdLocalization.HybridAccessRefining;
                AccessSearchResult route = shown.SearchResult;
                var stats = new LocStrFormatted(string.Format(
                    AtdLocalization.HybridAccessStats.TranslatedString,
                    route.Cost, route.TraversalCost, route.GeneratedWorkCost));
                var column = new Column();
                column.Tooltip(AtdLocalization.HybridAccessLegend.AsFormatted);
                column.Add(new Label(title.AsFormatted).FontSize(16).NoTextWrap(),
                    new Label(stats).FontSize(14).NoTextWrap());
                s_routePanel.ShowGeneral(title.AsFormatted, showForever: true);
                s_routePanel.Body.SetChildren(column,
                    new ButtonIcon(Button.General, "Assets/Unity/UserInterface/Toolbar/MapPin.svg",
                        () => s_uiContext?.CameraController.PanTo(route.StartOrigin.CenterTile2f))
                        .IconSize(16.px()).MarginLeft(8.pt())
                        .Tooltip(AtdLocalization.ZoomToAccessActionTooltip.AsFormatted),
                    new ButtonText(Button.Primary, AtdLocalization.HybridAccessAccept.AsFormatted, () =>
                    {
                        if (StillShowing()) review.TryAccept(shown);
                    }).MarginLeft(8.pt()),
                    new ButtonText(Button.General, AtdLocalization.HybridAccessCancel.AsFormatted, () =>
                    {
                        if (StillShowing()) manager.Cancel(handle, "UserCancelled");
                    }).MarginLeft(8.pt()));

                bool StillShowing() => !s_accesswayManagerSuspendedForSave
                    && ReferenceEquals(s_previewRoute, shown) && ReferenceEquals(handle.Work, work)
                    && ReferenceEquals(work.RouteReview, review) && review.Accepted == null;

                if (!ReferenceEquals(s_previewRoute, shown))
                    BuildAccessRouteOverlay(shown);
                s_previewRoute = shown;
                return true;
            }
            catch (Exception ex)
            {
                // A failed prompt must never place a route or strand the queue.
                HideAccessRoutePreview();
                manager.Cancel(handle, "RouteReviewUnavailable");
                s_log.Exception(ex, "ATD access route preview");
                return false;
            }
        }

        private static void HideAccessRoutePreview()
        {
            s_previewRoute = null;
            s_previewPath.Clear();
            s_previewWork.Clear();
            if (s_routePanel == null) return;
            try
            {
                s_routePanel.Hide();
                s_routePanel.Body.Clear();
            }
            catch (Exception ex)
            {
                // The UI root can already have been disposed during world teardown.
                s_routePanel = null;
                LogExperimentalAccessDebug("[ATD Access] preview cleanup: " + ex.Message);
            }
        }

        private static void BuildAccessRouteOverlay(AccessSearchExecutionOutcome shown)
        {
            s_previewPath.Clear();
            s_previewWork.Clear();
            var terrain = s_desigManager?.TerrainManager;
            if (terrain == null)
                throw new InvalidOperationException("Access route cannot be displayed.");

            // Project onto current terrain so a future ramp deep below the
            // surface can be inspected before any excavation has happened.
            foreach (var point in AccessRouteReview.PreviewPoints(shown.SearchResult))
                Add(s_previewPath, point.Tile, point.Offset);
            foreach (var cell in shown.Plan.Designations)
                Add(s_previewWork, cell.Origin + new RelTile2i(2, 2), 0f);
            foreach (var cleanup in shown.Plan.CleanupOrigins)
                Add(s_previewWork, cleanup.Origin + new RelTile2i(2, 2), 0f);

            void Add(List<Vector3> points, Tile2i tile, float offset)
            {
                if (!terrain.IsValidCoord(tile)) return;
                points.Add(new Vector3((tile.X + offset) * 2f,
                    terrain.GetHeight(tile).ToUnityUnits() + 0.6f, (tile.Y + offset) * 2f));
            }
        }

        private static void DrawAccessRoutePreview()
        {
            if (s_previewRoute == null || UnityEngine.Event.current.type != EventType.Repaint)
                return;
            var camera = Camera.main;
            if (camera == null) return;
            Color previous = GUI.color;
            Matrix4x4 matrix = GUI.matrix;
            try
            {
                Vector2? last = null;
                foreach (Vector3 point in s_previewPath)
                {
                    Vector3 screen = camera.WorldToScreenPoint(point);
                    if (screen.z <= 0f) { last = null; continue; }
                    var next = new Vector2(screen.x, Screen.height - screen.y);
                    if (last.HasValue)
                    {
                        Vector2 delta = next - last.Value;
                        GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, last.Value);
                        GUI.color = new Color(0.02f, 0.09f, 0.12f, 0.85f);
                        GUI.DrawTexture(new Rect(last.Value.x - 1, last.Value.y - 3, delta.magnitude + 2, 6), Texture2D.whiteTexture);
                        GUI.color = Color.cyan;
                        GUI.DrawTexture(new Rect(last.Value.x - 1, last.Value.y - 1.5f, delta.magnitude + 2, 3), Texture2D.whiteTexture);
                        GUI.matrix = matrix;
                    }
                    last = next;
                }
                foreach (Vector3 point in s_previewWork)
                {
                    Vector3 screen = camera.WorldToScreenPoint(point);
                    if (screen.z <= 0f) continue;
                    GUI.color = Color.black;
                    GUI.DrawTexture(new Rect(screen.x - 4, Screen.height - screen.y - 4, 8, 8), Texture2D.whiteTexture);
                    GUI.color = new Color(1f, 0.76f, 0.12f);
                    GUI.DrawTexture(new Rect(screen.x - 3, Screen.height - screen.y - 3, 6, 6), Texture2D.whiteTexture);
                }
            }
            finally
            {
                GUI.matrix = matrix;
                GUI.color = previous;
            }
        }
    }
}
