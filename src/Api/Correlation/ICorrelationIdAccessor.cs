namespace SsasStudio.Api.Correlation;

public interface ICorrelationIdAccessor
{
    string CorrelationId { get; set; }
}

// Request-scoped; registered as Scoped in DI.
public sealed class CorrelationIdAccessor : ICorrelationIdAccessor
{
    public string CorrelationId { get; set; } = string.Empty;
}
