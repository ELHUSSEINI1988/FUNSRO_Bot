using System;

namespace FunSro.Core.Components;

public enum LoginStage { Idle, StartingClient, ConnectingGateway, LoginDelay, Authenticating, ConnectingAgent, WaitingForCharacter, SelectingCharacter, WaitingForReady, Queued, Ready, Retrying, Recovering, ManualInterventionRequired, Stopped }
public enum LoginFailure { ConnectionTimeout, GatewayUnavailable, NetworkFailure, ClientStartupFailure, ClientCrash, InitializationTimeout, InvalidCredentials, Banned, VerificationRequired, Maintenance, AuthenticationRejected, CharacterSelectionFailed, UnsafeClientOwnership, SingleAttemptLimit }

public sealed record LoginRecoveryOptions(bool Enabled = false, int TimeoutSeconds = 60, int RetryDelaySeconds = 10, int MaximumAttempts = 5, bool RestartClient = false, bool ForceClose = false)
{
    public bool KeepReconnecting { get; init; }
    public LoginRecoveryOptions Validated() => this with { TimeoutSeconds = Math.Clamp(TimeoutSeconds, 15, 600), RetryDelaySeconds = Math.Clamp(RetryDelaySeconds, 10, 600), MaximumAttempts = Math.Clamp(MaximumAttempts, 1, 10) };
}

// Monotonic, transport-free policy. The host supplies proven events and owns all side effects.
public sealed class LoginRecoveryPolicy
{
    private readonly object _gate = new();
    public bool RecoveringPatrol { get; private set; }
    public LoginRecoveryOptions Options { get; private set; } = new();
    public LoginStage Stage { get; private set; }
    public LoginFailure? Failure { get; private set; }
    public LoginStage? FailedStage { get; private set; }
    public long Generation { get; private set; }
    public int Attempt { get; private set; }
    public long TotalAttempts { get; private set; }
    public long Deadline { get; private set; }
    public long NextRetry { get; private set; }
    public bool AuthenticationSubmitted { get; private set; }
    public bool Active => Stage != LoginStage.Idle && Stage != LoginStage.Stopped && Stage != LoginStage.ManualInterventionRequired;

    public long Begin(LoginRecoveryOptions options, long now)
    {
        lock (_gate)
        {
            Options = options.Validated(); Attempt = 1; TotalAttempts = 1; Failure = null; FailedStage = null;
            RecoveringPatrol = false;
            return BeginAttempt(now);
        }
    }

    private long BeginAttempt(long now)
    {
        Generation++; AuthenticationSubmitted = false; NextRetry = 0;
        Stage = LoginStage.StartingClient; Deadline = now + Options.TimeoutSeconds * 1000L;
        return Generation;
    }

    public bool Advance(long generation, LoginStage stage, long now)
    {
        lock (_gate)
        {
            if (generation != Generation || !Active || Stage == LoginStage.Retrying || Stage == LoginStage.Recovering) return false;
            // Duplicate events cannot extend a phase deadline indefinitely or regress an authenticated session.
            if (Stage == stage) return true;
            if (Stage == LoginStage.Ready && stage != LoginStage.Ready) return false;
            Stage = stage;
            Deadline = stage is LoginStage.Ready or LoginStage.Queued ? 0 : now + Options.TimeoutSeconds * 1000L;
            if (stage == LoginStage.Ready) { Failure = null; NextRetry = 0; RecoveringPatrol = false; }
            return true;
        }
    }

    public bool TrySubmitAuthentication(long generation, long now)
    {
        lock (_gate)
        {
            if (generation != Generation || !Active || AuthenticationSubmitted || Stage is LoginStage.Ready or LoginStage.Retrying or LoginStage.Recovering) return false;
            AuthenticationSubmitted = true; Stage = LoginStage.Authenticating;
            Deadline = now + Options.TimeoutSeconds * 1000L; return true;
        }
    }

    public bool DelayAuthentication(long generation, int milliseconds, long now)
    {
        lock (_gate)
        {
            if (generation != Generation || !Active || AuthenticationSubmitted || Stage is LoginStage.Retrying or LoginStage.Recovering or LoginStage.Ready) return false;
            Stage = LoginStage.LoginDelay; Deadline = now + Math.Clamp(milliseconds, 0, 600000) + Options.TimeoutSeconds * 1000L; return true;
        }
    }

    public bool Fail(long generation, LoginFailure failure, long now)
    {
        lock (_gate)
        {
            if (generation != Generation || !Active || Stage is LoginStage.Retrying or LoginStage.Recovering) return false;
            if (Stage == LoginStage.Ready) Attempt = 0; // A later disconnect starts a new consecutive-failure budget.
            FailedStage = Stage; Failure = failure; Deadline = 0;
            bool temporary = failure is LoginFailure.ConnectionTimeout or LoginFailure.GatewayUnavailable or LoginFailure.NetworkFailure or LoginFailure.ClientStartupFailure or LoginFailure.ClientCrash or LoginFailure.InitializationTimeout or LoginFailure.Maintenance;
            if (!temporary || !Options.Enabled || ((!Options.KeepReconnecting || RecoveringPatrol) && Attempt >= Options.MaximumAttempts))
            { Stage = LoginStage.ManualInterventionRequired; NextRetry = 0; return true; }
            long backoff = Math.Min(600, Options.RetryDelaySeconds * (1L << Math.Min(Attempt, 6)) / 2);
            // Open the circuit between exhausted batches; never turn persistence into rapid retries.
            if (Options.KeepReconnecting && Attempt >= Options.MaximumAttempts) backoff = Math.Max(300, backoff);
            Stage = LoginStage.Retrying; NextRetry = now + Math.Max(Options.RetryDelaySeconds, backoff) * 1000L;
            return true;
        }
    }

    public bool TryBeginPatrolRecovery(long generation, long now)
    {
        lock (_gate)
        {
            if (generation != Generation || Stage != LoginStage.Ready || !Options.Enabled || !Options.RestartClient)
                return false;
            RecoveringPatrol = true;
            return Fail(generation, LoginFailure.NetworkFailure, now);
        }
    }

public void CheckTimeout(long now, bool ready)
        {
            lock (_gate)
            {
                if (ready && RecoveringPatrol && Stage == LoginStage.Retrying) return;
                // Do not auto-reset to Ready if we are in a forced recovery (ClientCrash) Retrying state.
                // This allows the recovery to proceed to TryClaimRecovery even when Game.Ready is true.
                if (ready && Stage != LoginStage.Idle && Stage != LoginStage.Stopped && Stage != LoginStage.Retrying) { Stage = LoginStage.Ready; Deadline = NextRetry = 0; Failure = null; RecoveringPatrol = false; return; }
                if (ready && Stage == LoginStage.Retrying && Failure != LoginFailure.ClientCrash) { Stage = LoginStage.Ready; Deadline = NextRetry = 0; Failure = null; RecoveringPatrol = false; return; }
                if (Active && Deadline > 0 && now >= Deadline) Fail(Generation, LoginFailure.InitializationTimeout, now);
            }
        }

public bool TryClaimRecovery(long now, bool ready, out long generation)
        {
            lock (_gate)
            {
                CheckTimeout(now, ready); generation = Generation;
                // Allow claiming recovery for forced relog (ClientCrash) even when ready=true
                bool allowReady = Stage == LoginStage.Retrying && Failure == LoginFailure.ClientCrash;
                if (!allowReady && (ready || Stage != LoginStage.Retrying || now < NextRetry)) return false;
                Stage = LoginStage.Recovering; return true;
            }
        }

    public bool RestartAfterRecovery(long generation, long now)
    {
        lock (_gate)
        {
            if (Generation != generation || Stage != LoginStage.Recovering) return false;
            if (Options.KeepReconnecting && Attempt >= Options.MaximumAttempts) Attempt = 0;
            Attempt++; if (TotalAttempts < long.MaxValue) TotalAttempts++;
            BeginAttempt(now); return true;
        }
    }

    // A claimed temporary failure may be reset; Ready, Stop and stale attempts may not.
    public bool CanResetFailedClient(long generation, bool ready)
    {
        lock (_gate) return (!ready || Failure == LoginFailure.ClientCrash) && Generation == generation && Stage == LoginStage.Recovering
            && Failure is LoginFailure.ConnectionTimeout or LoginFailure.GatewayUnavailable
                or LoginFailure.NetworkFailure or LoginFailure.ClientStartupFailure
                or LoginFailure.ClientCrash or LoginFailure.InitializationTimeout or LoginFailure.Maintenance;
    }

    public void Stop(bool requireManual = false, LoginFailure? reason = null)
    {
        lock (_gate)
        {
            if (reason.HasValue) { FailedStage = Stage; Failure = reason; }
            Generation++; Stage = requireManual ? LoginStage.ManualInterventionRequired : LoginStage.Stopped; Deadline = NextRetry = 0;
            RecoveringPatrol = false;
        }
    }
}
