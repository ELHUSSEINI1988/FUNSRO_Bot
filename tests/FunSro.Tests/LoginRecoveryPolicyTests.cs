using FunSro.Core.Components;
using Xunit;

namespace FunSro.Tests;

public class LoginRecoveryPolicyTests
{
    private static readonly LoginRecoveryOptions Enabled =
        new(Enabled: true, TimeoutSeconds: 60, RetryDelaySeconds: 10, MaximumAttempts: 5);

    [Fact]
    public void Begin_StartsTheFirstAttempt()
    {
        var policy = new LoginRecoveryPolicy();

        var generation = policy.Begin(Enabled, 1000);

        Assert.Equal(1, generation);
        Assert.Equal(LoginStage.StartingClient, policy.Stage);
        Assert.Equal(1, policy.Attempt);
        Assert.Equal(1, policy.TotalAttempts);
        Assert.Equal(61000, policy.Deadline);
        Assert.True(policy.Active);
        Assert.Null(policy.Failure);
    }

    [Fact]
    public void Options_Validated_ClampsToSupportedRanges()
    {
        var validated = new LoginRecoveryOptions(TimeoutSeconds: 1, RetryDelaySeconds: 1, MaximumAttempts: 99).Validated();

        Assert.Equal(15, validated.TimeoutSeconds);
        Assert.Equal(10, validated.RetryDelaySeconds);
        Assert.Equal(10, validated.MaximumAttempts);
    }

    [Fact]
    public void Advance_IgnoresStaleGeneration()
    {
        var policy = new LoginRecoveryPolicy();
        var generation = policy.Begin(Enabled, 0);

        Assert.False(policy.Advance(generation + 1, LoginStage.ConnectingGateway, 1000));
        Assert.Equal(LoginStage.StartingClient, policy.Stage);
    }

    [Fact]
    public void Advance_RepeatedStageDoesNotExtendTheDeadline()
    {
        var policy = new LoginRecoveryPolicy();
        var generation = policy.Begin(Enabled, 0);

        Assert.True(policy.Advance(generation, LoginStage.StartingClient, 30000));
        Assert.Equal(60000, policy.Deadline);
    }

    [Fact]
    public void Advance_ReadyCannotRegress()
    {
        var policy = new LoginRecoveryPolicy();
        var generation = policy.Begin(Enabled, 0);
        Assert.True(policy.Advance(generation, LoginStage.Ready, 1000));

        Assert.False(policy.Advance(generation, LoginStage.Authenticating, 2000));
        Assert.Equal(LoginStage.Ready, policy.Stage);
        Assert.Equal(0, policy.Deadline);
    }

    [Fact]
    public void Fail_WithoutRetries_RequiresManualIntervention()
    {
        var policy = new LoginRecoveryPolicy();
        var generation = policy.Begin(new LoginRecoveryOptions(), 0);

        Assert.True(policy.Fail(generation, LoginFailure.NetworkFailure, 5000));

        Assert.Equal(LoginStage.ManualInterventionRequired, policy.Stage);
        Assert.Equal(LoginFailure.NetworkFailure, policy.Failure);
        Assert.Equal(LoginStage.StartingClient, policy.FailedStage);
        Assert.False(policy.Active);
    }

    [Fact]
    public void Fail_InvalidCredentials_IsNeverRetried()
    {
        var policy = new LoginRecoveryPolicy();
        var generation = policy.Begin(Enabled, 0);

        policy.Fail(generation, LoginFailure.InvalidCredentials, 1000);

        Assert.Equal(LoginStage.ManualInterventionRequired, policy.Stage);
    }

    [Fact]
    public void Fail_TemporaryFailureSchedulesBackoff()
    {
        var policy = new LoginRecoveryPolicy();
        var generation = policy.Begin(Enabled, 0);

        Assert.True(policy.Fail(generation, LoginFailure.ConnectionTimeout, 0));

        Assert.Equal(LoginStage.Retrying, policy.Stage);
        // min(600, 10 * 2 / 2) = 10 seconds, floored at RetryDelaySeconds.
        Assert.Equal(10000, policy.NextRetry);
    }

    [Fact]
    public void TryClaimRecovery_WaitsForTheBackoff()
    {
        var policy = new LoginRecoveryPolicy();
        var generation = policy.Begin(Enabled, 0);
        policy.Fail(generation, LoginFailure.ConnectionTimeout, 0);

        Assert.False(policy.TryClaimRecovery(9999, false, out _));
        Assert.True(policy.TryClaimRecovery(10000, false, out var claimed));

        Assert.Equal(generation, claimed);
        Assert.Equal(LoginStage.Recovering, policy.Stage);
    }

    [Fact]
    public void TryClaimRecovery_NeverClaimsWhileReady()
    {
        var policy = new LoginRecoveryPolicy();
        var generation = policy.Begin(Enabled, 0);
        policy.Fail(generation, LoginFailure.ConnectionTimeout, 0);

        Assert.False(policy.TryClaimRecovery(20000, ready: true, out _));
        Assert.Equal(LoginStage.Ready, policy.Stage);
    }

    [Fact]
    public void RestartAfterRecovery_StartsANewAttempt()
    {
        var policy = new LoginRecoveryPolicy();
        var generation = policy.Begin(Enabled, 0);
        policy.Fail(generation, LoginFailure.ConnectionTimeout, 0);
        Assert.True(policy.TryClaimRecovery(10000, false, out var claimed));

        Assert.True(policy.RestartAfterRecovery(claimed, 10000));

        Assert.Equal(LoginStage.StartingClient, policy.Stage);
        Assert.Equal(2, policy.Attempt);
        Assert.Equal(2, policy.TotalAttempts);
        Assert.Equal(70000, policy.Deadline);
    }

    [Fact]
    public void RestartAfterRecovery_RejectsStaleGeneration()
    {
        var policy = new LoginRecoveryPolicy();
        var generation = policy.Begin(Enabled, 0);
        policy.Fail(generation, LoginFailure.ConnectionTimeout, 0);
        policy.TryClaimRecovery(10000, false, out var claimed);

        Assert.False(policy.RestartAfterRecovery(claimed + 1, 10000));
    }

    [Fact]
    public void CanResetFailedClient_OnlyDuringRecoveryOfATemporaryFailure()
    {
        var policy = new LoginRecoveryPolicy();
        var generation = policy.Begin(Enabled, 0);
        policy.Fail(generation, LoginFailure.Maintenance, 0);
        policy.TryClaimRecovery(10000, false, out var claimed);

        Assert.True(policy.CanResetFailedClient(claimed, ready: false));
        Assert.False(policy.CanResetFailedClient(claimed, ready: true));
    }

    [Fact]
    public void CheckTimeout_ReadyClearsTheFailure()
    {
        var policy = new LoginRecoveryPolicy();
        policy.Begin(Enabled, 0);

        policy.CheckTimeout(5000, ready: true);

        Assert.Equal(LoginStage.Ready, policy.Stage);
        Assert.Null(policy.Failure);
        Assert.Equal(0, policy.Deadline);
        Assert.Equal(0, policy.NextRetry);
    }

    [Fact]
    public void CheckTimeout_ExpiredDeadlineFails()
    {
        var policy = new LoginRecoveryPolicy();
        policy.Begin(new LoginRecoveryOptions(), 0);

        policy.CheckTimeout(60000, ready: false);

        Assert.Equal(LoginStage.ManualInterventionRequired, policy.Stage);
        Assert.Equal(LoginFailure.InitializationTimeout, policy.Failure);
    }

    [Fact]
    public void TrySubmitAuthentication_OnlyOncePerAttempt()
    {
        var policy = new LoginRecoveryPolicy();
        var generation = policy.Begin(Enabled, 0);

        Assert.True(policy.TrySubmitAuthentication(generation, 1000));
        Assert.Equal(LoginStage.Authenticating, policy.Stage);
        Assert.True(policy.AuthenticationSubmitted);

        Assert.False(policy.TrySubmitAuthentication(generation, 2000));
    }

    [Fact]
    public void DelayAuthentication_IsRejectedAfterSubmission()
    {
        var policy = new LoginRecoveryPolicy();
        var generation = policy.Begin(Enabled, 0);

        Assert.True(policy.DelayAuthentication(generation, 1500, 1000));
        Assert.Equal(LoginStage.LoginDelay, policy.Stage);
        Assert.Equal(1000 + 1500 + 60000, policy.Deadline);

        policy.TrySubmitAuthentication(generation, 3000);
        Assert.False(policy.DelayAuthentication(generation, 1500, 4000));
    }

    [Fact]
    public void Stop_InvalidatesTheGeneration()
    {
        var policy = new LoginRecoveryPolicy();
        var generation = policy.Begin(Enabled, 0);

        policy.Stop();

        Assert.False(policy.Active);
        Assert.Equal(LoginStage.Stopped, policy.Stage);
        Assert.Equal(generation + 1, policy.Generation);
        Assert.False(policy.Advance(generation, LoginStage.ConnectingGateway, 1000));
    }
}
