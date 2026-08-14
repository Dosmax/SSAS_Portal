using System.Diagnostics;

namespace SsasStudio.Api.Diagnostics;

/// <summary>
/// Times each stage of the query pipeline separately (TASK-0033).
///
/// The reason this exists is a measurement mistake worth not repeating: TASK-0031 subtracted
/// SSAS time from total server time and called the remainder "serialization". TASK-0032 then
/// showed most of that remainder was the metadata read, and that what was left did not scale
/// with the result -- 2,938 rows cost 94 ms while 19,085 rows cost about 12,000 ms. A
/// subtraction cannot tell you which stage grew. Only separate timers can.
///
/// Records durations and counts only. Never a filter value, a member caption or a cell, per
/// .claude/rules/backend.md.
/// </summary>
public sealed class QueryStageTimings
{
    private readonly long _start = Stopwatch.GetTimestamp();
    private long _mark;

    public double MetadataMs { get; private set; }
    public double ValidationMs { get; private set; }
    public double PlanningMs { get; private set; }
    public double SsasMs { get; private set; }
    public double TransformMs { get; private set; }

    /// <summary>
    /// Serialization and the response write are measured by the caller that owns them -- the
    /// controller returns an object and ASP.NET serializes it afterwards, so a timer inside
    /// the action cannot see that stage at all. Left settable for the middleware that can.
    /// </summary>
    public double SerializationMs { get; set; }

    public QueryStageTimings() => _mark = _start;

    /// <summary>Closes the current stage and opens the next.</summary>
    private double Lap()
    {
        var now = Stopwatch.GetTimestamp();
        var elapsed = Stopwatch.GetElapsedTime(_mark, now).TotalMilliseconds;
        _mark = now;
        return elapsed;
    }

    public void MetadataDone() => MetadataMs = Lap();

    public void ValidationDone() => ValidationMs = Lap();

    public void PlanningDone() => PlanningMs = Lap();

    public void SsasDone() => SsasMs = Lap();

    public void TransformDone() => TransformMs = Lap();

    /// <summary>Everything between the action starting and the last stage closing.</summary>
    public double TotalActionMs => Stopwatch.GetElapsedTime(_start, Stopwatch.GetTimestamp()).TotalMilliseconds;

    /// <summary>
    /// What the timed stages do NOT account for. A large positive value here means the cost is
    /// somewhere this instrumentation does not yet look, which is worth knowing rather than
    /// silently attributing to the last stage that happened to be measured.
    /// </summary>
    public double UnattributedMs =>
        TotalActionMs - (MetadataMs + ValidationMs + PlanningMs + SsasMs + TransformMs);
}
