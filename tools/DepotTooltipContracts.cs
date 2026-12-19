// Run with Mono after building the mods. See docs/test/vehicle-depot-preassignment.md.
using System;
using System.Reflection;
using System.Runtime.Serialization;

internal static class DepotTooltipContracts
{
    private const BindingFlags Methods = BindingFlags.Static | BindingFlags.NonPublic;

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }

    // Skip Unity's native visual tree. Seed the real promises as they exist after first use.
    private static object SeedTooltip(Assembly ui, object component)
    {
        var promise = FormatterServices.GetUninitializedObject(
            ui.GetType("Mafi.Unity.UiToolkit.Library.SimpleTooltipPromise", true));
        var property = component.GetType().GetProperty("ExistingTooltip");
        var option = property.PropertyType.GetMethod("Some").Invoke(null, new[] { promise });
        property.SetValue(component, option, null);
        return promise;
    }

    private static bool HasText(object promise)
    {
        return (bool)promise.GetType().GetMethod("HasDataToShow").Invoke(promise, null);
    }

    private static void Main(string[] args)
    {
        if (args.Length < 2) throw new ArgumentException("Expected Mafi.Unity.dll and one or more mod DLLs.");
        var ui = Assembly.LoadFrom(args[0]);
        var inspector = ui.GetType("Mafi.Unity.Ui.Inspectors.VehicleDepotInspector", true).BaseType;
        var item = inspector.GetNestedType("QueueItemUi", BindingFlags.NonPublic)
            .MakeGenericType(inspector.GetGenericArguments());
        var overlay = item.GetField("m_deleteOverlay", BindingFlags.NonPublic | BindingFlags.Instance);
        var slot = FormatterServices.GetUninitializedObject(item);
        var button = FormatterServices.GetUninitializedObject(overlay.FieldType);
        overlay.SetValue(slot, button);
        var slotTip = SeedTooltip(ui, slot);
        var buttonTip = SeedTooltip(ui, button);

        var patches = new Type[args.Length - 1];
        for (int i = 1; i < args.Length; i++)
        {
            var mod = Assembly.LoadFrom(args[i]);
            var patch = mod.GetType(mod.GetName().Name + ".PreAllocationPatches", true);
            patches[i - 1] = patch;
            var set = patch.GetMethod("SetQueueDecoration", Methods);
            var clear = patch.GetMethod("ClearQueueDecoration", Methods);
            string text = string.Format("Pre-assigned to <b>{0}</b>", "Tower");
            set.Invoke(null, new[] { slot, text });
            Check(HasText(slotTip) && HasText(buttonTip), "Missing initial tooltip.");
            Check((bool)clear.Invoke(null, new[] { slot }), "The slot border should reset.");
            Check(!HasText(slotTip) && !HasText(buttonTip), "A reused slot retained its tower.");

            // Simulate the other mod taking over the same button with an identical tower name.
            set.Invoke(null, new[] { slot, text });
            string newer = new string(text.ToCharArray());
            patch.GetMethod("SetQueueTooltip", Methods).Invoke(null, new[] { button, newer });
            Check((bool)clear.Invoke(null, new[] { slot }), "Lost ownership of the slot.");
            Check(!HasText(slotTip) && HasText(buttonTip), "Erased a newer button tooltip.");
            Console.WriteLine("PASS " + mod.GetName().Name + " depot tooltip cleanup");
        }

        foreach (var first in patches)
        foreach (var second in patches)
        {
            if (first == second) continue;
            string text = "Pre-assigned to <b>Tower</b>";
            first.GetMethod("SetQueueDecoration", Methods).Invoke(null, new[] { slot, text });
            second.GetMethod("SetQueueDecoration", Methods).Invoke(null, new[] { slot, new string(text.ToCharArray()) });
            Check(!(bool)first.GetMethod("ClearQueueDecoration", Methods).Invoke(null, new[] { slot }),
                "The old owner reset the new border.");
            Check(HasText(slotTip) && HasText(buttonTip), "The old owner erased the new tooltip.");
            second.GetMethod("ClearQueueDecoration", Methods).Invoke(null, new[] { slot });
            Check(!HasText(slotTip) && !HasText(buttonTip), "The new owner failed to clean up.");
            Console.WriteLine("PASS " + first.Namespace + " to " + second.Namespace);
        }
    }
}
