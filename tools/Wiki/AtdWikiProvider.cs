// Copyright (c) 2026 Kayser. Licensed under the MIT License.
// Only the isolated wiki build compiles this file. Player builds support 0.8.8.
using System;
using System.Collections.Generic;
using System.Globalization;
using Mafi;
using Mafi.Base;
using Mafi.Core.Entities.Static;
using Mafi.Core.Prototypes;
using Mafi.Core.Wiki;
using Mafi.Localization;
using L = AutoTerrainDesignations.AtdLocalization;

namespace AutoTerrainDesignations;

[GlobalDependency(RegistrationMode.AsAllInterfaces)]
internal sealed partial class AtdWikiProvider : WikiProvider
{
    private const string Prefix = "AutoTerrainDesignations.";
    private const string SettingKind = Prefix + "setting";
    private readonly ProtosDb m_protos;

    public AtdWikiProvider(ProtosDb protos) => m_protos = protos;

    public override void Register(WikiRegistrar wiki)
    {
        var settings = wiki.Items(SettingKind, "Setting", "Settings", Settings, s => s.Item)
            .Treatment(WikiTreatment.Rows);
        settings.Field("settingDescription", "Description", s => s.Item.Description);
        settings.Field("factoryDefault", "Factory default", s => s.Default);
        settings.Field("scope", "Applies to", s => s.Scope);
        settings.Field("towerOverride", "Can override per tower", s => s.Tower ? L.TowerOverlayYes : L.TowerOverlayNo);

        var features = wiki.Items(Prefix + "feature", "Feature", "Features", Features, f => f.Item)
            .Treatment(WikiTreatment.Page);
        features.Field("building", "Building", f => f.Building.HasValue
            ? m_protos.Get<StaticEntityProto>(f.Building.Value) : Option<StaticEntityProto>.None);
        features.Raw("settings", "Related settings", WikiType.REFERENCES, (f, _) =>
        {
            if (f.Settings.Length == 0) return null;
            var refs = new WikiJsonArray();
            foreach (var key in f.Settings) refs.Add(Prefix + "Setting_" + key);
            return refs;
        }).TargetKind(SettingKind);
    }

    // Fail on stale documentation. Never read a saved setting or the user's configured preference.
    private static void CheckFactory(string key, string expected)
    {
        var value = AutoDepthDesignation.Field(key).Factory;
        if (Convert.ToString(value, CultureInfo.InvariantCulture) != expected)
            throw new InvalidOperationException($"Check the wiki default for {key}. Expected {expected}, found {value}.");
    }

    private sealed class Setting
    {
        internal readonly WikiItem Item;
        internal readonly LocStr Default, Scope;
        internal readonly bool Tower;
        internal Setting(string id, LocStr name, LocStr description, LocStr value, LocStr scope, bool tower)
        {
            Item = new WikiItem(Prefix + "Setting_" + id, name, description);
            Default = value;
            Scope = scope;
            Tower = tower;
        }
    }

    private sealed class Feature
    {
        internal readonly WikiItem Item;
        internal readonly StaticEntityProto.ID? Building;
        internal readonly string[] Settings;
        internal Feature(string id, LocStr name, LocStr description, StaticEntityProto.ID? building, params string[] settings)
        {
            Item = new WikiItem(Prefix + "Feature_" + id, name, description);
            Building = building;
            Settings = settings;
        }
    }
}
