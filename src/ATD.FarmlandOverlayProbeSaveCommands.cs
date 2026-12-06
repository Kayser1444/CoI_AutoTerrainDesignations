#if DEBUG
using System;
using System.Collections.Generic;
using Mafi;
using Mafi.Core;
using Mafi.Core.Console;
using Mafi.Core.SaveGame;
using Mafi.Unity;

namespace AutoTerrainDesignations;

[GlobalDependency(RegistrationMode.AsSelf, false, false)]
public sealed class FarmlandOverlayProbeSaveCommands
{
    private readonly IMain m_main;
    private readonly SaveManager m_saves;

    public FarmlandOverlayProbeSaveCommands(IMain main, SaveManager saves)
    {
        m_main = main;
        m_saves = saves;
    }

    [ConsoleCommand(true, true, "Save a separate farmland overlay probe fixture.", "atd_farmland_probe_save")]
    private string SaveProbe(string suffix)
    {
        string name = ProbeName(suffix);
        foreach (var group in m_main.FileSystemHelper.GetAllSavesGroupedAndSorted())
            foreach (var save in group.Saves)
                if (save.GameName == m_saves.GameName && save.NameNoExtension == name)
                    return "Probe save already exists. Use a new suffix.";
        m_saves.RequestGameSave(name);
        return "Requested save " + name;
    }

    [ConsoleCommand(true, true, "Reload the named probe fixture with ATD omitted from the active mod list.", "atd_farmland_probe_load_without_atd")]
    private string LoadProbeWithoutAtd(string suffix)
    {
        if (m_main.IsInitializingScene || m_saves.IsSavePending)
            return "Wait for the scene transition or save to finish.";
        string name = ProbeName(suffix);
        foreach (var group in m_main.FileSystemHelper.GetAllSavesGroupedAndSorted())
        {
            foreach (var save in group.Saves)
            {
                if (save.GameName != m_saves.GameName || save.NameNoExtension != name || save.IsRecoverySave)
                    continue;
                var ids = new HashSet<string>();
                foreach (var mod in m_main.LoadedMods)
                    if (mod.Manifest.Id != "AutoTerrainDesignations")
                        ids.Add(mod.Manifest.Id);
                var selected = m_main.AvailableMods.Filter(mod => ids.Contains(mod.Manifest.Id));
                Log.Info($"[ATD Farmland Overlay Probe] Loading '{name}' through the normal loader with ATD omitted.");
                m_main.LoadGame(save, selected);
                return "Probe load requested.";
            }
        }
        return "Probe save not found.";
    }

    private static string ProbeName(string suffix)
    {
        if (suffix.Length == 0 || System.Linq.Enumerable.Any(suffix, c => !char.IsLetterOrDigit(c)))
            throw new ArgumentException("Use an alphanumeric probe suffix.");
        return "FarmlandOverlayProbe-" + suffix;
    }
}
#endif
