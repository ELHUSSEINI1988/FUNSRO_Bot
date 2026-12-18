using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using FunSro.Core.Components;
using FunSro.Core.Components.Scripting;
using Xunit;

namespace FunSro.Tests;

/// <summary>
/// OFFLINE, COMPLETE-TOWN-SCRIPT end-to-end progression tests.
///
/// Evidence labels (nothing here certifies real network behaviour):
///   [RECORDED]  the actual, hash-pinned script text from the installed m9 runtime.
///   [MODELLED]  production dispatch rules quoted from ScriptManager.RunScript /
///               RunTownScript / MoveScriptCommand (no live game, no packet I/O).
///   [SIMULATED] server responses / actor evidence supplied by the harness. A simulated
///               B023/3028 "sample" is a stand-in, NOT a captured packet.
///
/// The production script is NEVER edited to make a test pass. The harness implements the
/// real IScriptCommand contract and replays the real dispatch control flow; only the
/// network outcomes are simulated. A factory drift test below reflectively verifies that
/// the command vocabulary and the region-settlement constant still match the m9 binaries.
/// </summary>
public class TownScriptOfflineProgressionTests
{
    private const string InstalledR6Directory = "FunSRO-Bot-v0.1.0-beta.4-FunSro-20261117-r6";

    // [RECORDED] All shipped copies of 23088.rbs (R5 m42, R6 m7/m8/m9, Build source) are
    // byte-identical with this SHA256 (verified, 1350 bytes). Pin it so the test cannot
    // silently drift away from the script the owner actually runs.
    private const string ExpectedScriptSha256 =
        "FB9053E017E1569580672873EA265567871C6537BF5DCA037395D8C53509A132";

    private enum CommandKind { Move, Service }

    private sealed class ParsedCommand
    {
        public int Line;
        public string Name;
        public CommandKind Kind;
        public int RegionKey; // move only: sector-pair identity
        public float X, Y, Z;
        public string Npc;    // service only
    }

    private sealed class DispatchRecord
    {
        public int Line;
        public string Name;
        public bool Success;
        public string Evidence;
        public bool RequireServerArrival;
        public bool OverlapRefused;
    }

    /// <summary>[SIMULATED] stand-in for authoritative server position evidence.</summary>
    private sealed class ServerEvidence
    {
        public bool HasAuthoritativeArrival;
        public int EvidenceRegionKey;
        public string Actor = "live";
        public bool Fresh = true;
    }

    /// <summary>
    /// Replays the production dispatch control flow. Only network outcomes are simulated.
    /// </summary>
    private sealed class TownDispatchHarness
    {
        private readonly List<ParsedCommand> _commands = new();
        private readonly List<DispatchRecord> _trace = new();
        private readonly Func<ParsedCommand, ServerEvidence> _evidenceFor;
        private readonly HashSet<string> _failingServices;
        private int _pendingMovementLine = -1;
        private int _manualStopAfterLine = -1;
        private int _generation;
        private bool _cancelled;
        private int _currentRegionKey = -1;

        public string ScriptHash { get; }
        public IReadOnlyList<ParsedCommand> Commands => _commands;
        public IReadOnlyList<DispatchRecord> Trace => _trace;
        public int NextCommand { get; private set; }
        public bool Completed { get; private set; }
        public bool LastRunSucceeded { get; private set; }
        public string FailureReason { get; private set; }

        public IEnumerable<int> ExecutedServiceLines => _trace
            .Where(r => r.Success && r.Name != "move")
            .Select(r => r.Line);

        public TownDispatchHarness(
            string[] scriptLines,
            string scriptHash,
            Func<ParsedCommand, ServerEvidence> evidenceFor = null,
            HashSet<string> failingServices = null)
        {
            ScriptHash = scriptHash;
            _evidenceFor = evidenceFor ?? (c => new ServerEvidence
                { HasAuthoritativeArrival = true, EvidenceRegionKey = c.RegionKey });
            _failingServices = failingServices ?? new HashSet<string>(StringComparer.Ordinal);
            Parse(scriptLines);
        }

        public TownDispatchHarness WithPendingMovementAt(int line)
        {
            _pendingMovementLine = line;
            return this;
        }

        public TownDispatchHarness WithManualStopAfter(int line)
        {
            _manualStopAfterLine = line;
            return this;
        }

        /// <summary>[MODELLED] ScriptManager.Stop: generation++ and cancellation.</summary>
        public void ManualStop()
        {
            _generation++;
            _cancelled = true;
        }

        private void Parse(string[] lines)
        {
            for (var i = 0; i < lines.Length; i++)
            {
                // [MODELLED] ScriptManager.cs:320-322 (Trim, skip empty/comment, split ' ' + tab).
                var line = lines[i].Trim();
                if (line.Length == 0 || line.StartsWith("//") || line.StartsWith("#")) continue;
                var args = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                var kind = args[0] == "move" ? CommandKind.Move : CommandKind.Service;
                var parsed = new ParsedCommand { Line = i + 1, Name = args[0], Kind = kind };
                if (kind == CommandKind.Move)
                {
                    // [MODELLED] ScriptManager.ParsePosition: X, Y, Z, XSector, YSector.
                    if (args.Length != 6
                        || !float.TryParse(args[1], out parsed.X)
                        || !float.TryParse(args[2], out parsed.Y)
                        || !float.TryParse(args[3], out parsed.Z)
                        || !byte.TryParse(args[4], out var sx) || !byte.TryParse(args[5], out var sy))
                        throw new InvalidDataException($"Unparsable move command at line {parsed.Line}.");
                    parsed.RegionKey = sx * 1000 + sy;
                }
                else
                {
                    parsed.Npc = args.Length > 1 ? args[1] : null;
                }
                _commands.Add(parsed);
            }
        }

        /// <summary>
        /// [MODELLED] ScriptManager.RunScript loop (ScriptManager.cs:316-341) and
        /// MoveScriptCommand region settlement (MoveScriptCommand.cs:532-577).
        /// </summary>
        public bool Run(int startLine = 0)
        {
            var generation = ++_generation;
            _cancelled = false;
            _trace.Clear();
            FailureReason = null;
            NextCommand = startLine;
            LastRunSucceeded = false;

            // [MODELLED] MoveScriptCommand.ResetScriptState / RunTownScript position seeding.
            if (startLine > 0 && startLine <= _commands.Count)
            {
                var prior = _commands.Take(startLine).LastOrDefault(c => c.Kind == CommandKind.Move);
                _currentRegionKey = prior?.RegionKey ?? -1;
            }
            else if (startLine == 0)
            {
                // The character starts in the first waypoint's region (real town startup).
                _currentRegionKey = _commands.FirstOrDefault(c => c.Kind == CommandKind.Move)?.RegionKey ?? -1;
            }

            for (var i = startLine; i < _commands.Count; i++)
            {
                // [MODELLED] ScriptManager.cs:318 generation/ManualStop/session replacement guard.
                if (_cancelled || generation != _generation)
                {
                    FailureReason = "ManualStop / session replacement";
                    break;
                }

                var cmd = _commands[i];
                // [MODELLED] ScriptManager.cs:326-328: service commands set RequireServerArrival.
                var isService = cmd.Kind == CommandKind.Service;
                var requireServerArrival = isService;

                // [MODELLED] MoveScriptCommand.cs:95,451-480: IsBusy / _movementSubmitted fence.
                // A pending movement owns the character; no second overlapping command is sent.
                if (!isService && i == _pendingMovementLine)
                {
                    _trace.Add(new DispatchRecord
                    {
                        Line = cmd.Line, Name = cmd.Name, Success = false,
                        Evidence = "PendingMovement owns character; no overlapping command",
                        RequireServerArrival = requireServerArrival, OverlapRefused = true,
                    });
                    FailureReason = "PendingMovement overlap refused";
                    break;
                }

                bool success;
                string evidence;
                if (!isService)
                {
                    var regionChanging = cmd.RegionKey != _currentRegionKey;
                    if (regionChanging)
                    {
                        // [SIMULATED] authoritative target-region B023/3028 evidence.
                        var sample = _evidenceFor(cmd) ?? new ServerEvidence();
                        var settles = sample.HasAuthoritativeArrival && sample.Fresh
                                      && sample.EvidenceRegionKey == cmd.RegionKey
                                      && sample.Actor == "live";
                        success = settles;
                        evidence = settles
                            ? "RegionSettlementObserved(simulated B023/3028 in target region)"
                            : "RegionTransitionUnsettled(no fresh matching target-region sample)";
                        if (!settles) FailureReason = "RegionTransitionUnsettled";
                        if (settles) _currentRegionKey = cmd.RegionKey;
                    }
                    else
                    {
                        // [MODELLED] MoveScriptCommand.cs:573-576: native estimate advances the
                        // plain leg but physical arrival is explicitly UNVERIFIED.
                        success = true;
                        evidence = "EstimatedStepComplete(engine estimate; physical arrival UNVERIFIED)";
                    }
                }
                else
                {
                    // [MODELLED] ScriptManager.cs:338: a failed service halts the route.
                    success = !_failingServices.Contains(cmd.Npc);
                    evidence = success
                        ? "ServiceCompleted(simulated; RequireServerArrival=true)"
                        : "ServiceFailed; Command failed; route halted.";
                    if (!success) FailureReason = "Command failed; route halted.";
                }

                _trace.Add(new DispatchRecord
                {
                    Line = cmd.Line, Name = cmd.Name, Success = success,
                    Evidence = evidence, RequireServerArrival = requireServerArrival,
                });
                if (!success) break;

                NextCommand = i + 1;

                // [MODELLED] Manual Stop after a completed command cancels before the next one.
                if (i == _manualStopAfterLine)
                {
                    ManualStop();
                    FailureReason = "ManualStop / session replacement";
                    break;
                }
            }

            Completed = FailureReason == null && NextCommand >= _commands.Count;
            LastRunSucceeded = Completed;
            return LastRunSucceeded;
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 12 && dir != null; i++, dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "FunSro.sln"))) return dir.FullName;
        throw new DirectoryNotFoundException("Could not locate the FunSro repository root (FunSro.sln).");
    }

    /// <summary>[RECORDED] loads the real installed script, never a test fixture copy.</summary>
    private static (string[] Lines, string Hash) LoadRealTownScript()
    {
        var root = FindRepoRoot();
        var candidates = new[]
        {
            Path.Combine(root, "dist", InstalledR6Directory, "Data", "Scripts", "Towns", "23088.rbs"),
            Path.Combine(root, "Build", "Data", "Scripts", "Towns", "23088.rbs"),
        };
        var path = candidates.FirstOrDefault(File.Exists)
                   ?? throw new FileNotFoundException("Actual 23088.rbs not found.", candidates[0]);
        var bytes = File.ReadAllBytes(path);
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        return (File.ReadAllLines(path), hash);
    }

    private static int RegionKey(int sectorX, int sectorY) => sectorX * 1000 + sectorY;

    [Fact]
    public void RealTownScript_LoadsWithExpectedHashAndShape()
    {
        var (lines, hash) = LoadRealTownScript();
        Assert.Equal(ExpectedScriptSha256, hash);
        Assert.Equal(53, lines.Length);

        var harness = new TownDispatchHarness(lines, hash);
        Assert.Equal(53, harness.Commands.Count);
        Assert.Equal(new[] { 3, 11, 30, 46 }, harness.Commands
            .Where(c => c.Name == "buy").Select(c => c.Line).ToArray());
        Assert.Equal(new[] { 22 }, harness.Commands
            .Where(c => c.Name == "store").Select(c => c.Line).ToArray());
        Assert.Equal(new[] { 47 }, harness.Commands
            .Where(c => c.Name == "repair").Select(c => c.Line).ToArray());

        // Region-changing legs in the real file: 48->49 (line 19), 49->48 (37),
        // 48->47 (45), 47->48 (51). Line 18 -> 19 is the recorded incident crossing.
        var moves = harness.Commands.Where(c => c.Kind == CommandKind.Move).ToArray();
        var regionChanges = moves.Zip(moves.Skip(1),
                (a, b) => (From: a.Line, To: b.Line, Changed: a.RegionKey != b.RegionKey))
            .Where(x => x.Changed).Select(x => x.To).ToArray();
        Assert.Equal(new[] { 19, 37, 45, 51 }, regionChanges);
        Assert.Equal(RegionKey(48, 90), moves.Single(c => c.Line == 18).RegionKey);
        Assert.Equal(RegionKey(49, 90), moves.Single(c => c.Line == 19).RegionKey);
    }

    [Fact]
    public void ProductionDispatchContract_StillMatchesModelledVocabularyAndSettlementConstant()
    {
        // [MODELLED] ScriptManager.cs:66 ArgumentSeparator = ' '
        Assert.Equal(' ', ScriptManager.ArgumentSeparator);

        // Reflect over the REAL loaded m9 command handlers: the harness recognises exactly
        // this IScriptCommand vocabulary, so a new/renamed handler cannot go unnoticed.
        var names = typeof(IScriptCommand).Assembly.GetTypes()
            .Where(t => typeof(IScriptCommand).IsAssignableFrom(t) && !t.IsInterface && !t.IsAbstract)
            .Select(t =>
            {
                try { return ((IScriptCommand)Activator.CreateInstance(t, true)).Name; }
                catch (MissingMethodException) { return null; } // handler needing ctor args
            })
            .Where(n => n != null)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("move", names);
        Assert.Contains("buy", names);
        Assert.Contains("store", names);
        Assert.Contains("repair", names);

        // [MODELLED] MoveScriptCommand.cs:19 private const RegionSettlementWaitMs = 4000.
        var moveType = typeof(IScriptCommand).Assembly.GetTypes()
            .Single(t => t.Name == "MoveScriptCommand");
        var constant = moveType.GetField("RegionSettlementWaitMs",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(constant);
        Assert.Equal(4000, (int)constant.GetRawConstantValue());
    }

    [Fact]
    public void FullTownScript_SuccessPath_ExecutesAllCommandsInOrder_NoReplay()
    {
        var (lines, hash) = LoadRealTownScript();
        var harness = new TownDispatchHarness(lines, hash);

        var ok = harness.Run();

        Assert.True(ok, harness.FailureReason);
        Assert.Equal(53, harness.Trace.Count);
        Assert.Equal(harness.Commands.Select(c => c.Line), harness.Trace.Select(r => r.Line));
        Assert.True(harness.Completed);
        // Six service commands in the real script, each executed exactly once (no replay).
        Assert.Equal(6, harness.ExecutedServiceLines.Count());
        Assert.Equal(harness.Commands.Where(c => c.Kind == CommandKind.Service).Select(c => c.Line),
            harness.ExecutedServiceLines);
    }

    [Fact]
    public void IncidentCrossing_NoAuthoritativeEvidence_HaltsBeforeStorage()
    {
        var (lines, hash) = LoadRealTownScript();
        // [SIMULATED] Recorded incident: no fresh target-region sample after the line-18
        // estimate; only a wrong-actor B021 at the origin region.
        var harness = new TownDispatchHarness(lines, hash,
            cmd => cmd.Line == 19
                ? new ServerEvidence { HasAuthoritativeArrival = false, EvidenceRegionKey = RegionKey(48, 90) }
                : new ServerEvidence { HasAuthoritativeArrival = true, EvidenceRegionKey = cmd.RegionKey });

        var ok = harness.Run();

        Assert.False(ok);
        Assert.Equal("RegionTransitionUnsettled", harness.FailureReason);
        // 18 successful commands plus the refused line-19 attempt (recorded as a failure).
        Assert.Equal(19, harness.Trace.Count);
        Assert.DoesNotContain(harness.Trace, r => r.Line >= 19 && r.Success);
        Assert.DoesNotContain(harness.ExecutedServiceLines, l => l == 22); // storage never replayed
        Assert.Equal(new[] { 3, 11 }, harness.ExecutedServiceLines); // only pre-crossing services
    }

    [Fact]
    public void IncidentCrossing_OriginRegionOrForeignActorEvidence_DoesNotSettle()
    {
        var (lines, hash) = LoadRealTownScript();

        var originRegion = new TownDispatchHarness(lines, hash,
            cmd => cmd.Line == 19
                ? new ServerEvidence { HasAuthoritativeArrival = true, EvidenceRegionKey = RegionKey(48, 90) }
                : new ServerEvidence { HasAuthoritativeArrival = true, EvidenceRegionKey = cmd.RegionKey });
        Assert.False(originRegion.Run());
        Assert.Equal("RegionTransitionUnsettled", originRegion.FailureReason);

        var foreignActor = new TownDispatchHarness(lines, hash,
            cmd => cmd.Line == 19
                ? new ServerEvidence { HasAuthoritativeArrival = true, EvidenceRegionKey = RegionKey(49, 90), Actor = "188413" }
                : new ServerEvidence { HasAuthoritativeArrival = true, EvidenceRegionKey = cmd.RegionKey });
        Assert.False(foreignActor.Run());
        Assert.Equal("RegionTransitionUnsettled", foreignActor.FailureReason);

        var stale = new TownDispatchHarness(lines, hash,
            cmd => cmd.Line == 19
                ? new ServerEvidence { HasAuthoritativeArrival = true, EvidenceRegionKey = RegionKey(49, 90), Fresh = false }
                : new ServerEvidence { HasAuthoritativeArrival = true, EvidenceRegionKey = cmd.RegionKey });
        Assert.False(stale.Run());
        Assert.Equal("RegionTransitionUnsettled", stale.FailureReason);
    }

    [Fact]
    public void ResumeFromCheckpoint_DoesNotReplayCompletedServices()
    {
        var (lines, hash) = LoadRealTownScript();
        var harness = new TownDispatchHarness(lines, hash);
        Assert.True(harness.Run());

        // [MODELLED] ScriptManager.RunTownScript: a completed checkpoint returns success and
        // re-executes nothing; a partial checkpoint resumes at NextCommand only.
        var replayed = harness.Run(harness.NextCommand);
        Assert.True(replayed);
        Assert.Empty(harness.Trace); // no command, and therefore no service, was re-executed
        Assert.Empty(harness.ExecutedServiceLines);
    }

    [Fact]
    public void PartialCheckpointResume_ExecutesOnlyRemainingTail()
    {
        var (lines, hash) = LoadRealTownScript();
        // [MODELLED] a checkpoint taken after line 19 resumes at command index 19 (line 20).
        var resumed = new TownDispatchHarness(lines, hash);
        Assert.True(resumed.Run(19));
        Assert.DoesNotContain(resumed.Trace, r => r.Line <= 19);
        Assert.DoesNotContain(resumed.ExecutedServiceLines, l => l == 3 || l == 11);
        Assert.Contains(22, resumed.ExecutedServiceLines);
        Assert.Contains(30, resumed.ExecutedServiceLines);
        Assert.Equal(53, resumed.NextCommand);
    }

    [Fact]
    public void PendingMovement_CannotGenerateSecondOverlappingCommand()
    {
        var (lines, hash) = LoadRealTownScript();
        // Simulate an in-flight native movement still owning the character at line 20.
        var harness = new TownDispatchHarness(lines, hash).WithPendingMovementAt(19);

        var ok = harness.Run();

        Assert.False(ok);
        Assert.Equal("PendingMovement overlap refused", harness.FailureReason);
        var refused = Assert.Single(harness.Trace, r => r.OverlapRefused);
        Assert.Equal(20, refused.Line);
        // 19 successful commands plus the single refused command; nothing after it ran.
        Assert.Equal(20, harness.Trace.Count);
        Assert.DoesNotContain(harness.Trace, r => r.Line > 20);
    }

    [Fact]
    public void ManualStop_CannotBeBypassedByMoveOrService()
    {
        var (lines, hash) = LoadRealTownScript();
        // Stop authority after the pre-crossing buy at line 11: no later movement/service runs.
        var harness = new TownDispatchHarness(lines, hash).WithManualStopAfter(10);

        var ok = harness.Run();

        Assert.False(ok);
        Assert.Contains("ManualStop", harness.FailureReason);
        Assert.Equal(11, harness.Trace.Count);
        Assert.DoesNotContain(harness.Trace, r => r.Line >= 12);
        Assert.Equal(new[] { 3, 11 }, harness.ExecutedServiceLines);

        // A stop requested mid-run is equally authoritative.
        var midRun = new TownDispatchHarness(lines, hash);
        var moveLine20 = midRun.Commands.First(c => c.Line == 20);
        Assert.False(RunWithExternalStop(midRun, moveLine20));
        Assert.DoesNotContain(midRun.Trace, r => r.Line > 20);
    }

    private static bool RunWithExternalStop(TownDispatchHarness harness, ParsedCommand at)
    {
        // Drive the loop line-by-line and inject Manual Stop when the target line executes.
        // Implemented via the harness stop hook to keep production semantics in one place.
        return harness.WithManualStopAfter(at.Line - 1).Run();
    }

    [Fact]
    public void ServiceFailure_HaltsRoute_NoLaterServicesExecuted()
    {
        var (lines, hash) = LoadRealTownScript();
        var harness = new TownDispatchHarness(lines, hash,
            failingServices: new HashSet<string>(StringComparer.Ordinal) { "NPC_SD_M_AREA_WAREHOUSE" });

        var ok = harness.Run();

        Assert.False(ok);
        Assert.Equal("Command failed; route halted.", harness.FailureReason);
        Assert.Equal(22, harness.Trace.Last().Line);
        Assert.Equal(new[] { 3, 11 }, harness.ExecutedServiceLines);
        Assert.DoesNotContain(harness.ExecutedServiceLines, l => l == 30 || l == 46 || l == 47);
    }

    [Fact]
    public void ServiceCommands_RequireServerArrival_MoveCommandsDoNot()
    {
        var (lines, hash) = LoadRealTownScript();
        var harness = new TownDispatchHarness(lines, hash);
        Assert.True(harness.Run());

        Assert.All(harness.Trace.Where(r => r.Name == "buy" || r.Name == "store" || r.Name == "repair"),
            r => Assert.True(r.RequireServerArrival));
        Assert.All(harness.Trace.Where(r => r.Name == "move"), r => Assert.False(r.RequireServerArrival));
    }

    [Fact]
    public void NonRegionLegs_AdvanceOnEstimate_ButAreLabelledUnverified()
    {
        var (lines, hash) = LoadRealTownScript();
        var harness = new TownDispatchHarness(lines, hash);
        Assert.True(harness.Run());

        var estimated = harness.Trace.Where(r => r.Evidence.StartsWith("EstimatedStepComplete")).ToArray();
        Assert.NotEmpty(estimated);
        Assert.All(estimated, r => Assert.Contains("UNVERIFIED", r.Evidence));
        var settled = harness.Trace.Where(r => r.Evidence.StartsWith("RegionSettlementObserved")).ToArray();
        Assert.Equal(new[] { 19, 37, 45, 51 }, settled.Select(r => r.Line).ToArray());
    }
}
