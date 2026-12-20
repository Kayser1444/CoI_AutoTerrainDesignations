using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;

namespace AutoTerrainDesignations.Tools.AccessV2FixtureRunner
{
    internal static class Program
    {
        private static string s_modDirectory = string.Empty;
        private static string s_managedDirectory = string.Empty;

        private static int Main(string[] args)
        {
            bool replay = args.Length == 4
                && string.Equals(args[0], "replay", StringComparison.OrdinalIgnoreCase);
            bool benchmarkCodec = args.Length == 4
                && string.Equals(args[0], "codec-benchmark", StringComparison.OrdinalIgnoreCase);
            bool candidateReplay = args.Length == 4
                && string.Equals(args[0], "candidate-replay", StringComparison.OrdinalIgnoreCase);
            bool compatibleReplay = args.Length == 4
                && string.Equals(args[0], "compatible-replay", StringComparison.OrdinalIgnoreCase);
            bool traceCandidate = args.Length == 5
                && string.Equals(args[0], "trace-candidate", StringComparison.OrdinalIgnoreCase);
            bool benchmark = args.Length == 5
                && string.Equals(args[0], "benchmark", StringComparison.OrdinalIgnoreCase);
            bool corridorExperiment = args.Length == 6
                && string.Equals(args[0], "corridor-experiment", StringComparison.OrdinalIgnoreCase);
            bool corridorOverlay = args.Length == 5
                && string.Equals(args[0], "corridor-overlay", StringComparison.OrdinalIgnoreCase);
            bool bandTraining = args.Length == 5 && args[0] == "neural-samples";
            bool miningTerrain = args.Length == 5 && args[0] == "mining-terrain";
            bool neuralExperiment = (args.Length == 7 || args.Length == 8)
                && args[0] == "neural-experiment";
            bool auditCase = args.Length == 4
                && string.Equals(args[0], "audit-case", StringComparison.OrdinalIgnoreCase);
            bool reviewFixture = args.Length == 5 && args[0] == "review-fixture";
            bool captureFixture = args.Length == 3 && args[0] == "capture-fixture";
            bool clipboardFixture = args.Length == 3 && args[0] == "clipboard-fixture";
            bool reductionFixture = args.Length == 3
                && string.Equals(args[0], "reduction-fixture", StringComparison.OrdinalIgnoreCase);
            bool globalFixture = args.Length == 3
                && string.Equals(args[0], "global-fixture", StringComparison.OrdinalIgnoreCase);
            bool globalProfile = args.Length == 6 && args[0] == "global-profile";
            bool terrain = args.Length == 5 && args[0] == "terrain";
            bool caseMode = terrain || globalProfile || replay || benchmarkCodec || candidateReplay || reviewFixture
                || compatibleReplay || traceCandidate || benchmark || auditCase
                || captureFixture || clipboardFixture || reductionFixture || globalFixture
                || corridorExperiment || corridorOverlay || bandTraining || neuralExperiment || miningTerrain;
            if (!caseMode && args.Length != 2)
            {
                Console.Error.WriteLine(
                    "Usage:\n"
                    + "  AccessV2FixtureRunner terrain <ATD assembly> <CoI Managed directory> <file.terrain.gz> <recipe row>\n"
                    + "  AccessV2FixtureRunner global-profile <ATD assembly> <CoI Managed directory> <input.atd.gz> <narrow|neural|ordinary|hybrid>[-baseline|-reuse] <visits>\n"
                    + "  AccessV2FixtureRunner <ATD assembly> <CoI Managed directory>\n"
                    + "  AccessV2FixtureRunner replay <ATD assembly> <CoI Managed directory> <case directory>\n"
                    + "  AccessV2FixtureRunner candidate-replay <ATD assembly> <CoI Managed directory> <case directory>\n"
                    + "  AccessV2FixtureRunner compatible-replay <ATD assembly> <CoI Managed directory> <case directory>\n"
                    + "  AccessV2FixtureRunner audit-case <ATD assembly> <CoI Managed directory> <case directory>\n"
                    + "  AccessV2FixtureRunner review-fixture <ATD assembly> <CoI Managed directory> <case directory or .mine> <accept|refine|cancel>\n"
                    + "  AccessV2FixtureRunner capture-fixture <ATD assembly> <CoI Managed directory>\n"
                    + "  AccessV2FixtureRunner clipboard-fixture <Replay Lab ATD assembly> <CoI Managed directory>\n"
                    + "  AccessV2FixtureRunner reduction-fixture <ATD assembly> <CoI Managed directory>\n"
                    + "  AccessV2FixtureRunner global-fixture <Replay Lab ATD assembly> <CoI Managed directory>\n"
                    + "  AccessV2FixtureRunner trace-candidate <ATD assembly> <CoI Managed directory> <case directory> <trace.csv>\n"
                    + "  AccessV2FixtureRunner benchmark <ATD assembly> <CoI Managed directory> <case directory> <repetitions>\n"
                    + "  AccessV2FixtureRunner corridor-experiment <ATD assembly> <CoI Managed directory> <case directory> <budget seconds> <ordinary|guided|multi>\n"
                    + "  AccessV2FixtureRunner corridor-overlay <ATD assembly> <CoI Managed directory> <case directory> <overlay.csv>\n"
                    + "  AccessV2FixtureRunner mining-terrain <ATD assembly> <CoI Managed directory> <mining directory> <terrain.bin>\n"
                    + "  AccessV2FixtureRunner neural-samples <ATD assembly> <CoI Managed directory> <case directory or .mine> <samples.csv>\n"
                    + "  AccessV2FixtureRunner neural-experiment <ATD assembly> <CoI Managed directory> <case directory or .mine> <budget seconds> <model> <ordinary|geometry|neural|hybrid> [padding cells]\n"
                    + "  AccessV2FixtureRunner codec-benchmark <ATD assembly> <CoI Managed directory> <case directory>");
                return 2;
            }

            string assemblyPath = Path.GetFullPath(args[caseMode ? 1 : 0]);
            s_modDirectory = Path.GetDirectoryName(assemblyPath) ?? string.Empty;
            s_managedDirectory = Path.GetFullPath(args[caseMode ? 2 : 1]);
            AppDomain.CurrentDomain.AssemblyResolve += ResolveAssembly;
            try
            {
                Assembly assembly = Assembly.LoadFrom(assemblyPath);
                if (globalFixture)
                {
                    Type globalRoutes = assembly.GetType(
                        "AutoTerrainDesignations.Access.Reduction.ReducedAccessDomainFixtures", true);
                    MethodInfo routes = globalRoutes.GetMethod("ValidateGlobalRoutes",
                        BindingFlags.Static | BindingFlags.NonPublic)
                        ?? throw new InvalidOperationException("Global routes require EnableReplayLab=true.");
                    Console.WriteLine(routes.Invoke(null, null));
                    return 0;
                }
                if (captureFixture)
                    return RunIsolatedFixture(assembly, "AutoTerrainDesignations.Access.AccessCaptureFixtures",
                        "ValidateCaptureLifecycleAndProjection");
                if (reductionFixture)
                    return RunIsolatedFixture(assembly, "AutoTerrainDesignations.Access.Reduction.ReducedAccessDomainFixtures");
                Type? replayFixtures = assembly.GetType(
                    "AutoTerrainDesignations.Access.AccessSearchReplayFixtures");
                if (caseMode && replayFixtures == null)
                {
                    Console.Error.WriteLine(
                        "This command requires an ATD build with the replay lab enabled. "
                        + "Build it with .\\build.ps1 -ReplayLab.");
                    return 2;
                }
                const string patternFixtures = "AutoTerrainDesignations.Clipboard.TerrainDesignationPatternFixtures";
                if (clipboardFixture)
                    return RunIsolatedFixture(assembly, patternFixtures);
                if (terrain)
                {
                    PrintAssemblyIdentity(assembly);
                    var type = assembly.GetType("AutoTerrainDesignations.Access.TerrainRegression", true);
                    Console.WriteLine(type.GetMethod("Replay", BindingFlags.Static | BindingFlags.NonPublic)!
                        .Invoke(null, new object[] { Path.GetFullPath(args[3]), args[4] }));
                    return 0;
                }
                if (globalProfile)
                {
                    PrintAssemblyIdentity(assembly);
                    var type = assembly.GetType("AutoTerrainDesignations.Access.GlobalSearchProfile", true);
                    type.GetMethod("Run", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null,
                        new object[] { Path.GetFullPath(args[3]), args[4], int.Parse(args[5]) });
                    return 0;
                }
                if (replay)
                    return ReplayCase(assembly, Path.GetFullPath(args[3]));
                if (candidateReplay || compatibleReplay)
                    return ReplayCandidate(
                        assembly,
                        Path.GetFullPath(args[3]),
                        allowGameAssemblyMismatch: compatibleReplay);
                if (auditCase)
                    return AuditCase(
                        assembly, Path.GetFullPath(args[3]));
                if (traceCandidate)
                    return TraceCandidate(
                        assembly,
                        Path.GetFullPath(args[3]),
                        Path.GetFullPath(args[4]));
                if (benchmarkCodec)
                    return BenchmarkCodec(
                        assembly, Path.GetFullPath(args[3]));
                if (reviewFixture)
                {
                    PrintAssemblyIdentity(assembly);
                    var facade = assembly.GetType(
                        "AutoTerrainDesignations.Access.AccessSearchReplayFacade", true);
                    var run = facade.GetMethod("RunReviewFixture", BindingFlags.Static | BindingFlags.NonPublic)
                        ?? throw new MissingMethodException(facade.FullName, "RunReviewFixture");
                    Console.WriteLine(run.Invoke(null, new object[] { Path.GetFullPath(args[3]), args[4] }));
                    return 0;
                }
                if (neuralExperiment)
                {
                    PrintAssemblyIdentity(assembly);
                    Type facade = assembly.GetType(
                        "AutoTerrainDesignations.Access.AccessSearchReplayFacade", true);
                    MethodInfo run = facade.GetMethod("RunNeuralExperiment",
                        BindingFlags.Static | BindingFlags.NonPublic)
                        ?? throw new MissingMethodException(facade.FullName, "RunNeuralExperiment");
                    object[] parameters = {
                        Path.GetFullPath(args[3]), int.Parse(args[4]), Path.GetFullPath(args[5]),
                        args[6], args.Length == 8 ? int.Parse(args[7]) : 3 };
                    // Archived replay builds predate the live improvement callback.
                    if (run.GetParameters().Length == 6)
                        parameters = parameters.Concat(new object[] { (Action<string>)Console.WriteLine }).ToArray();
                    Console.WriteLine(run.Invoke(null, parameters));
                    return 0;
                }
                if (bandTraining || miningTerrain)
                {
                    PrintAssemblyIdentity(assembly);
                    Type facade = assembly.GetType(
                        miningTerrain ? "AutoTerrainDesignations.Access.AccessMiningScenario"
                            : "AutoTerrainDesignations.Access.AccessSearchReplayFacade", true);
                    string method = miningTerrain ? "Export" : "ExportBandTrainingExamples";
                    MethodInfo export = facade.GetMethod(method,
                        BindingFlags.Static | BindingFlags.NonPublic)
                        ?? throw new MissingMethodException(facade.FullName, method);
                    Console.WriteLine(export.Invoke(null, new object[] {
                        Path.GetFullPath(args[3]), Path.GetFullPath(args[4]) }));
                    return 0;
                }
                if (corridorOverlay)
                    return ExportCorridorOverlay(assembly, Path.GetFullPath(args[3]),
                        Path.GetFullPath(args[4]));
                if (corridorExperiment)
                {
                    int corridorCount = args[5] switch
                    {
                        "ordinary" => 0,
                        "guided" => 1,
                        "multi" => 4,
                        _ => -1,
                    };
                    if (!int.TryParse(args[4], out int budgetSeconds)
                        || corridorCount < 0)
                    {
                        Console.Error.WriteLine("Specify a budget in seconds and one of ordinary, guided, or multi.");
                        return 2;
                    }
                    return RunCorridorExperiment(assembly, Path.GetFullPath(args[3]),
                        budgetSeconds, corridorCount);
                }
                if (benchmark)
                {
                    if (!int.TryParse(args[4], out int repetitions))
                    {
                        Console.Error.WriteLine(
                            "Benchmark repetitions must be an integer.");
                        return 2;
                    }
                    return BenchmarkCase(
                        assembly, Path.GetFullPath(args[3]), repetitions);
                }
                Type miningFixtures = assembly.GetType("AutoTerrainDesignations.AutoDepthDesignation", true);
                MethodInfo miningValidate = miningFixtures.GetMethod("ValidateMiningExtractionFixtures",
                    BindingFlags.Static | BindingFlags.NonPublic);
                if (miningValidate != null)
                {
                    object[] miningArgs = { string.Empty };
                    bool miningOk = (bool)(miningValidate.Invoke(null, miningArgs) ?? false);
                    Console.WriteLine($"Mining extraction fixtures: success={miningOk} failure={miningArgs[0]}");
                    if (!miningOk) return 1;
                }
                if (replayFixtures != null)
                {
                    if (RunIsolatedFixture(assembly, patternFixtures) != 0) return 1;
                    MethodInfo validateReplay = replayFixtures.GetMethod(
                        "ValidateAll",
                        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                        ?? throw new MissingMethodException(
                            replayFixtures.FullName, "ValidateAll");
                    object[] replayFixtureArgs = { string.Empty };
                    bool replayFixtureSuccess = (bool)(
                        validateReplay.Invoke(null, replayFixtureArgs) ?? false);
                    string replayFixtureFailure =
                        replayFixtureArgs[0] as string ?? string.Empty;
                    Console.WriteLine(
                        "Access replay codec fixtures: "
                        + $"success={replayFixtureSuccess} "
                        + $"failure={replayFixtureFailure}");
                    if (!replayFixtureSuccess) return 1;
                }
                Type propRemovalPolicy = assembly.GetType(
                    "AutoTerrainDesignations.ATDPropRemovalLifecyclePolicy", true);
                MethodInfo validatePropRemoval = propRemovalPolicy.GetMethod(
                    "ValidateFixtures",
                    BindingFlags.Static | BindingFlags.Public
                        | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException(
                        propRemovalPolicy.FullName, "ValidateFixtures");
                object[] propRemovalArgs = { string.Empty };
                bool propRemovalSuccess = (bool)(
                    validatePropRemoval.Invoke(null, propRemovalArgs) ?? false);
                string propRemovalFailure =
                    propRemovalArgs[0] as string ?? string.Empty;
                Console.WriteLine(
                    "Prop-removal lifecycle fixtures: "
                    + $"success={propRemovalSuccess} "
                    + $"failure={propRemovalFailure}");
                if (!propRemovalSuccess) return 1;
                Type fixtures = assembly.GetType(
                    "AutoTerrainDesignations.Access.V2.AccessV2Fixtures", true);
                MethodInfo validate = fixtures.GetMethod(
                    "ValidateAll",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException(fixtures.FullName, "ValidateAll");
                object[] invokeArgs = { string.Empty };
                bool success = (bool)(validate.Invoke(null, invokeArgs) ?? false);
                string failure = invokeArgs[0] as string ?? string.Empty;
                Console.WriteLine($"V2 geometry fixtures: success={success} failure={failure}");
                if (!success) return 1;

                Type coreSearch = assembly.GetType(
                    "AutoTerrainDesignations.Access.AccessPathSearch", true);
                MethodInfo validateCore = coreSearch.GetMethod(
                    "ValidateCoreTransitions",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException(
                        coreSearch.FullName, "ValidateCoreTransitions");
                object[] coreInvokeArgs = { string.Empty };
                bool coreSuccess = (bool)(
                    validateCore.Invoke(null, coreInvokeArgs) ?? false);
                string coreFailure = coreInvokeArgs[0] as string ?? string.Empty;
                Console.WriteLine(
                    $"V1 core fixtures: success={coreSuccess} failure={coreFailure}");
                if (!coreSuccess) return 1;

                Type state = assembly.GetType(
                    "AutoTerrainDesignations.AutoDepthDesignation", true);
                MethodInfo validateRemoval = state.GetMethod(
                    "ValidateGeneratedDesignationRemovalFixtures",
                    BindingFlags.Static | BindingFlags.Public
                        | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException(
                        state.FullName,
                        "ValidateGeneratedDesignationRemovalFixtures");
                object[] removalArgs = { string.Empty };
                bool removalSuccess = (bool)(
                    validateRemoval.Invoke(null, removalArgs) ?? false);
                string removalFailure =
                    removalArgs[0] as string ?? string.Empty;
                Console.WriteLine(
                    "Generated designation removal fixtures: "
                    + $"success={removalSuccess} "
                    + $"failure={removalFailure}");
                if (!removalSuccess) return 1;

                MethodInfo validateSettingsMigration = state.GetMethod(
                    "ValidateSettingsMigrationFixtures",
                    BindingFlags.Static | BindingFlags.Public
                        | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException(
                        state.FullName,
                        "ValidateSettingsMigrationFixtures");
                object[] settingsMigrationArgs = { string.Empty };
                bool settingsMigrationSuccess = (bool)(
                    validateSettingsMigration.Invoke(
                        null, settingsMigrationArgs) ?? false);
                string settingsMigrationFailure =
                    settingsMigrationArgs[0] as string ?? string.Empty;
                Console.WriteLine(
                    "Settings migration fixtures: "
                    + $"success={settingsMigrationSuccess} "
                    + $"failure={settingsMigrationFailure}");
                if (!settingsMigrationSuccess) return 1;

                Type retryFixtures = assembly.GetType(
                    "AutoTerrainDesignations.Access.AccessFailureRetryPolicyFixtures",
                    true);
                MethodInfo validateRetry = retryFixtures.GetMethod(
                    "ValidateAll",
                    BindingFlags.Static | BindingFlags.Public
                        | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException(
                        retryFixtures.FullName,
                        "ValidateAll");
                object[] retryArgs = { string.Empty };
                bool retrySuccess = (bool)(
                    validateRetry.Invoke(null, retryArgs) ?? false);
                string retryFailure = retryArgs[0] as string ?? string.Empty;
                Console.WriteLine(
                    "Access failure retry fixtures: "
                    + $"success={retrySuccess} "
                    + $"failure={retryFailure}");
                if (!retrySuccess) return 1;

                Type dryRunFixtures = assembly.GetType(
                    "AutoTerrainDesignations.Access.ExperimentalAccessDryRunResultFixtures",
                    true);
                MethodInfo validateDryRun = dryRunFixtures.GetMethod(
                    "ValidateAll",
                    BindingFlags.Static | BindingFlags.Public
                        | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException(
                        dryRunFixtures.FullName,
                        "ValidateAll");
                object[] dryRunArgs = { string.Empty };
                bool dryRunSuccess = (bool)(
                    validateDryRun.Invoke(null, dryRunArgs) ?? false);
                string dryRunFailure =
                    dryRunArgs[0] as string ?? string.Empty;
                Console.WriteLine(
                    "Request-scoped dry-run result fixtures: "
                    + $"success={dryRunSuccess} "
                    + $"failure={dryRunFailure}");
                if (!dryRunSuccess) return 1;

                MethodInfo validateFarmingOwnership = state.GetMethod(
                    "ValidateFarmingAccesswayOwnershipFixtures",
                    BindingFlags.Static | BindingFlags.Public
                        | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException(
                        state.FullName,
                        "ValidateFarmingAccesswayOwnershipFixtures");
                object[] farmingOwnershipArgs = { string.Empty };
                bool farmingOwnershipSuccess = (bool)(
                    validateFarmingOwnership.Invoke(
                        null, farmingOwnershipArgs) ?? false);
                string farmingOwnershipFailure =
                    farmingOwnershipArgs[0] as string ?? string.Empty;
                Console.WriteLine(
                    "Farming accessway ownership fixtures: "
                    + $"success={farmingOwnershipSuccess} "
                    + $"failure={farmingOwnershipFailure}");
                if (!farmingOwnershipSuccess) return 1;

                Type managerFixtures = assembly.GetType(
                    "AutoTerrainDesignations.Access.ATDAccesswayManagerFixtures",
                    true);
                MethodInfo validateManager = managerFixtures.GetMethod(
                    "ValidateAll",
                    BindingFlags.Static | BindingFlags.Public
                        | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException(
                        managerFixtures.FullName,
                        "ValidateAll");
                object[] managerArgs = { string.Empty };
                bool managerSuccess = (bool)(
                    validateManager.Invoke(null, managerArgs) ?? false);
                string managerFailure = managerArgs[0] as string ?? string.Empty;
                Console.WriteLine(
                    "Accessway manager fixtures: "
                    + $"success={managerSuccess} "
                    + $"failure={managerFailure}");
                if (!managerSuccess) return 1;

                Type workerFixtures = assembly.GetType(
                    "AutoTerrainDesignations.Access.Worker.AccessSearchWorkerFixtures",
                    true);
                MethodInfo validateWorker = workerFixtures.GetMethod(
                    "ValidateAll",
                    BindingFlags.Static | BindingFlags.Public
                        | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException(
                        workerFixtures.FullName, "ValidateAll");
                object[] workerArgs = { string.Empty };
                bool workerSuccess = (bool)(
                    validateWorker.Invoke(null, workerArgs) ?? false);
                string workerFailure =
                    workerArgs[0] as string ?? string.Empty;
                Console.WriteLine(
                    "Access search worker fixtures: "
                    + $"success={workerSuccess} failure={workerFailure}");
                if (!workerSuccess) return 1;

                Type acceptanceFixtures = assembly.GetType(
                    "AutoTerrainDesignations.Access.AccessPlacementAcceptancePolicyFixtures",
                    true);
                MethodInfo validateAcceptance = acceptanceFixtures.GetMethod(
                    "ValidateAll",
                    BindingFlags.Static | BindingFlags.Public
                        | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException(
                        acceptanceFixtures.FullName, "ValidateAll");
                object[] acceptanceArgs = { string.Empty };
                bool acceptanceSuccess = (bool)(
                    validateAcceptance.Invoke(null, acceptanceArgs) ?? false);
                string acceptanceFailure =
                    acceptanceArgs[0] as string ?? string.Empty;
                Console.WriteLine(
                    "Access placement acceptance fixtures: "
                    + $"success={acceptanceSuccess} "
                    + $"failure={acceptanceFailure}");
                return acceptanceSuccess ? 0 : 1;
            }
            catch (TargetInvocationException ex)
            {
                Console.Error.WriteLine(ex.InnerException ?? ex);
                return 1;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                return 1;
            }
            finally
            {
                AppDomain.CurrentDomain.AssemblyResolve -= ResolveAssembly;
            }
        }

        private static int RunIsolatedFixture(Assembly assembly, string typeName, string method = "ValidateAll")
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            Type fixtures = assembly.GetType(typeName, true);
            MethodInfo validate = fixtures.GetMethod(
                method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new MissingMethodException(fixtures.FullName, method);
            object[] args = { string.Empty };
            bool success = (bool)(validate.Invoke(null, args) ?? false);
            timer.Stop();
            Console.WriteLine(
                $"{fixtures.Name}.{method}: success={success} failure={args[0]} "
                + $"elapsedMs={timer.Elapsed.TotalMilliseconds:0.##}");
            if (success && timer.Elapsed > TimeSpan.FromSeconds(5))
            {
                Console.Error.WriteLine(
                    $"{fixtures.Name} exceeded the 5 second ceiling.");
                return 1;
            }
            return success ? 0 : 1;
        }

        private static int ReplayCase(Assembly assembly, string caseDirectory)
        {
            string assemblyPath = assembly.Location;
            string assemblyHash;
            using (SHA256 sha = SHA256.Create())
                assemblyHash = string.Concat(sha.ComputeHash(
                    File.ReadAllBytes(assemblyPath)).Select(
                        value => value.ToString("x2")));
            string buildTimestamp = assembly
                .GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(item => item.Key == "BuildTimestamp")?.Value
                ?? string.Empty;
            Console.WriteLine(
                $"ATD binary: path={assemblyPath} sha256={assemblyHash} "
                + $"buildTimestamp={buildTimestamp}");
            Type facade = assembly.GetType(
                "AutoTerrainDesignations.Access.AccessSearchReplayFacade", true);
            MethodInfo replay = facade.GetMethod(
                "TryReplayCase",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new MissingMethodException(facade.FullName, "TryReplayCase");
            object[] replayArgs = { caseDirectory, string.Empty };
            bool success = (bool)(replay.Invoke(null, replayArgs) ?? false);
            string report = replayArgs[1] as string ?? string.Empty;
            Console.WriteLine("Access search replay: " + report);
            return success ? 0 : 1;
        }

        private static int BenchmarkCodec(
            Assembly assembly, string caseDirectory)
        {
            Type facade = assembly.GetType(
                "AutoTerrainDesignations.Access.AccessSearchReplayFacade", true);
            MethodInfo benchmark = facade.GetMethod(
                "TryBenchmarkCaseCodec",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new MissingMethodException(
                    facade.FullName, "TryBenchmarkCaseCodec");
            object[] invokeArgs = { caseDirectory, string.Empty };
            bool success = (bool)(benchmark.Invoke(null, invokeArgs) ?? false);
            Console.WriteLine("Access replay codec benchmark: "
                + (invokeArgs[1] as string ?? string.Empty));
            return success ? 0 : 1;
        }

        private static int TraceCandidate(
            Assembly assembly,
            string caseDirectory,
            string tracePath)
        {
            Type facade = assembly.GetType(
                "AutoTerrainDesignations.Access.AccessSearchReplayFacade", true);
            MethodInfo trace = facade.GetMethod(
                "TryTraceCandidate",
                BindingFlags.Static | BindingFlags.Public
                    | BindingFlags.NonPublic)
                ?? throw new MissingMethodException(
                    facade.FullName, "TryTraceCandidate");
            object[] traceArgs =
            {
                caseDirectory,
                false,
                tracePath,
                string.Empty,
            };
            bool success = (bool)(trace.Invoke(null, traceArgs) ?? false);
            Console.WriteLine(
                "Access search expansion trace: "
                + (traceArgs[3] as string ?? string.Empty));
            return success ? 0 : 1;
        }

        private static int ReplayCandidate(
            Assembly assembly,
            string caseDirectory,
            bool allowGameAssemblyMismatch)
        {
            PrintAssemblyIdentity(assembly);
            Type facade = assembly.GetType(
                "AutoTerrainDesignations.Access.AccessSearchReplayFacade", true);
            MethodInfo replay = facade.GetMethod(
                "TryReplayCandidate",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new MissingMethodException(
                    facade.FullName, "TryReplayCandidate");
            object[] invokeArgs =
            {
                caseDirectory,
                allowGameAssemblyMismatch,
                string.Empty,
            };
            bool success = (bool)(replay.Invoke(null, invokeArgs) ?? false);
            Console.WriteLine("Access search candidate replay: "
                + (invokeArgs[2] as string ?? string.Empty));
            return success ? 0 : 1;
        }

        private static int ExportCorridorOverlay(
            Assembly assembly, string caseDirectory, string outputPath)
        {
            PrintAssemblyIdentity(assembly);
            Type facade = assembly.GetType(
                "AutoTerrainDesignations.Access.AccessSearchReplayFacade", true);
            MethodInfo method = facade.GetMethod("TryExportCorridorOverlay",
                BindingFlags.Static | BindingFlags.NonPublic)
                ?? throw new MissingMethodException(facade.FullName, "TryExportCorridorOverlay");
            object[] args = { caseDirectory, outputPath, string.Empty };
            bool success = (bool)(method.Invoke(null, args) ?? false);
            Console.WriteLine("Access corridor overlay: " + args[2]);
            return success ? 0 : 1;
        }

        private static int RunCorridorExperiment(
            Assembly assembly, string caseDirectory, int budgetSeconds, int corridorCount)
        {
            PrintAssemblyIdentity(assembly);
            Type facade = assembly.GetType(
                "AutoTerrainDesignations.Access.AccessSearchReplayFacade", true);
            MethodInfo method = facade.GetMethod("TryRunCorridorExperiment",
                BindingFlags.Static | BindingFlags.NonPublic)
                ?? throw new MissingMethodException(facade.FullName, "TryRunCorridorExperiment");
            object[] args = { caseDirectory, budgetSeconds, corridorCount, string.Empty };
            bool success = (bool)(method.Invoke(null, args) ?? false);
            Console.WriteLine("Access corridor experiment: " + args[3]);
            return success ? 0 : 1;
        }

        private static int BenchmarkCase(
            Assembly assembly,
            string caseDirectory,
            int repetitions)
        {
            PrintAssemblyIdentity(assembly);
            Type facade = assembly.GetType(
                "AutoTerrainDesignations.Access.AccessSearchReplayFacade", true);
            MethodInfo benchmark = facade.GetMethod(
                "TryBenchmarkCase",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new MissingMethodException(
                    facade.FullName, "TryBenchmarkCase");
            object[] invokeArgs =
            {
                caseDirectory,
                repetitions,
                false,
                string.Empty,
            };
            bool success = (bool)(benchmark.Invoke(null, invokeArgs) ?? false);
            Console.WriteLine("Access search benchmark: "
                + (invokeArgs[3] as string ?? string.Empty));
            return success ? 0 : 1;
        }

        private static int AuditCase(
            Assembly assembly,
            string caseDirectory)
        {
            PrintAssemblyIdentity(assembly);
            Type facade = assembly.GetType(
                "AutoTerrainDesignations.Access.AccessSearchReplayFacade", true);
            MethodInfo audit = facade.GetMethod(
                "TryAuditCase",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new MissingMethodException(
                    facade.FullName, "TryAuditCase");
            object[] invokeArgs = { caseDirectory, string.Empty };
            bool success = (bool)(audit.Invoke(null, invokeArgs) ?? false);
            Console.WriteLine("Access search case audit: "
                + (invokeArgs[1] as string ?? string.Empty));
            return success ? 0 : 1;
        }

        private static void PrintAssemblyIdentity(Assembly assembly)
        {
            string assemblyPath = assembly.Location;
            string assemblyHash;
            using (SHA256 sha = SHA256.Create())
                assemblyHash = string.Concat(sha.ComputeHash(
                    File.ReadAllBytes(assemblyPath)).Select(
                        value => value.ToString("x2")));
            string buildTimestamp = assembly
                .GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(item => item.Key == "BuildTimestamp")?.Value
                ?? string.Empty;
            Console.WriteLine(
                $"ATD binary: path={assemblyPath} sha256={assemblyHash} "
                + $"buildTimestamp={buildTimestamp}");
        }

        private static Assembly? ResolveAssembly(object sender, ResolveEventArgs args)
        {
            string fileName = new AssemblyName(args.Name).Name + ".dll";
            string modCandidate = Path.Combine(s_modDirectory, fileName);
            if (File.Exists(modCandidate)) return Assembly.LoadFrom(modCandidate);
            // A newer game's Managed folder must not mask a missing ATD dependency.
            if (fileName == "Newtonsoft.Json.dll")
                throw new FileNotFoundException("Missing bundled Json.NET assembly.", modCandidate);
            string managedCandidate = Path.Combine(s_managedDirectory, fileName);
            return File.Exists(managedCandidate)
                ? Assembly.LoadFrom(managedCandidate)
                : null;
        }
    }
}
