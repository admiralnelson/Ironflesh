using IronfleshTests.Runner;
using TaleWorlds.MountAndBlade;

namespace IronfleshTests.Tests;

/// <summary>
/// First assertion of every run (TESTING §6): Harmony and Ironflesh really loaded. A missing workshop Id is dropped
/// silently by the managed loader (ModuleHelper.cs:120-130), so check for the types, not the command line.
/// </summary>
internal sealed class HarnessLoadedTest : SingleStepTest
{
    public override string Name => "harness_loaded";
    public override TestSetup Setup => TestSetup.None;

    protected override void Run(RunContext ctx)
    {
        // Harmony: looked up by name, the test module has no compile-time reference to it.
        var harmonyAsm = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => a.GetName().Name == "0Harmony");
        Type? harmonyType = harmonyAsm?.GetType("HarmonyLib.Harmony", throwOnError: false);
        ctx.True("harmony_type_loaded", harmonyType != null,
            ("assembly_version", harmonyAsm?.GetName().Version?.ToString()),
            ("location", harmonyAsm?.Location));

        // Ironflesh: its submodule instance is registered (Module.CollectSubModules, Module.cs:111).
        var subModules = Module.CurrentModule.CollectSubModules();
        bool ironfleshSubModule = subModules.Any(s => s.GetType() == typeof(Ironflesh.IronfleshSubModule));
        ctx.True("ironflesh_submodule_loaded", ironfleshSubModule,
            ("submodules", subModules.Select(s => s.GetType().FullName).ToArray()));

        // Exactly one Ironflesh.dll, loaded from Modules\Ironflesh (the test module must not ship a copy).
        var ironfleshAsms = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => a.GetName().Name == "Ironflesh").Select(a => a.Location).ToArray();
        string location = typeof(Ironflesh.IronfleshSubModule).Assembly.Location.Replace('/', '\\');
        ctx.True("ironflesh_single_copy", ironfleshAsms.Length == 1
                                          && location.IndexOf(@"\Modules\Ironflesh\", StringComparison.OrdinalIgnoreCase) >= 0,
            ("locations", ironfleshAsms));

        ctx.Info("profile", ctx.Job.Profile);
    }
}
