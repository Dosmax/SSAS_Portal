using SsasStudio.Domain.Diagnostics;
using SsasStudio.Infrastructure.Ssas.Diagnostics;

namespace SsasStudio.Ssas.IntegrationTests;

public sealed class SsasErrorClassifierTests
{
    [Fact]
    public void Classify_Timeout_MapsToTimeoutCode()
    {
        var classified = SsasErrorClassifier.Classify(new TimeoutException("boom"));

        Assert.Equal(SsasErrorCode.Timeout, classified.ErrorCode);
        Assert.DoesNotContain("boom", classified.Message);
    }

    [Fact]
    public void Classify_OperationCanceled_MapsToCancelledCode()
    {
        var classified = SsasErrorClassifier.Classify(new OperationCanceledException());

        Assert.Equal(SsasErrorCode.Cancelled, classified.ErrorCode);
    }

    [Fact]
    public void Classify_UnknownException_MapsToUnknownCode_AndNeverLeaksRawMessage()
    {
        var raw = "internal detail that must never reach a caller";
        var classified = SsasErrorClassifier.Classify(new InvalidOperationException(raw));

        Assert.Equal(SsasErrorCode.Unknown, classified.ErrorCode);
        Assert.DoesNotContain(raw, classified.Message);
    }
}
