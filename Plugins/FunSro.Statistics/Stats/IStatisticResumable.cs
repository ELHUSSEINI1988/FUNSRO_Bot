namespace FunSro.Statistics.Stats;

/// <summary>
///     Implemented by calculators that must rebase their last observed value when a
///     statistics session resumes after the bot was stopped.
/// </summary>
internal interface IStatisticResumable
{
    /// <summary>
    ///     Rebases the calculator without clearing its accumulated values.
    /// </summary>
    void Resume();
}
