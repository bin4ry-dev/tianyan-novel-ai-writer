using System;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Assistant.Models;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public class ModelsFaultsTests
{
    private const string Key = "sk-test-4f7a1c9e-secret";

    [Fact]
    public void 生成诊断从类型和状态码取事实而不从包装异常文本取理由()
    {
        ModelCallException sdk = new("api_key=secret-value", new ClientResultException("secret-value", new ThrottledReply()));
        GenerationDiagnostic diagnostic = GenerationDiagnostics.FromException(sdk);
        Assert.Equal(GenerationCause.ProviderFailure, diagnostic.Cause);
        Assert.Equal(429, diagnostic.Count);
        Assert.Empty(diagnostic.Detail);
        Assert.DoesNotContain("secret-value", GenerationDiagnostics.Pack(diagnostic), StringComparison.Ordinal);
        Assert.Equal(GenerationCause.NetworkFailure,
            GenerationDiagnostics.FromException(new ModelCallException("secret-value", new IOException("secret-value"))).Cause);
        Assert.Equal(GenerationCause.Unknown,
            GenerationDiagnostics.FromException(new ModelCallException("超时secret-value", new InvalidOperationException("secret-value"))).Cause);
        sdk.Data["TY.ToolFault"] = "FetchSource";
        Assert.Equal(GenerationCause.ToolFailed, GenerationDiagnostics.FromException(sdk).Cause);
    }

    [Fact]
    public void TheIncidentChainReadsAsATimeoutInsteadOfEnglishSocketText()
    {
        Exception failure = new TaskCanceledException(
            "The operation was cancelled because it exceeded the configured timeout of 0:01:40.",
            new IOException(
                "Unable to read data from the transport connection: 由于线程退出或应用程序请求，已中止 I/O 操作。",
                new SocketException(995)));

        Assert.Equal(ModelsText.StatusFaultTimeout, ModelFaults.Describe(failure));
    }

    [Fact]
    public void AStallKeepsTheWatchdogsOwnSentenceWithoutDoublingItsPeriod()
    {
        string spoken = ModelFaults.Describe(
            new ModelStallException(ModelsText.StatusStalledMessage(300), 300, true, null));

        Assert.Equal(ModelsText.StatusStalledMessage(300).TrimEnd('。'), spoken);
        Assert.DoesNotContain("。", spoken, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAlreadyLocalizedFailureIsNeverWrappedTwice()
    {
        ModelCallException once = ModelFaults.Localized(new HttpRequestException("连不上"));

        Assert.Same(once, ModelFaults.Localized(once));
        Assert.Equal(ModelsText.StatusFaultUnknown, ModelFaults.Describe(once));
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public void ARejectedKeyNamesTheKeyInsteadOfTheStatusNumber(int status)
    {
        Assert.Equal(
            ModelsText.StatusFaultUnauthorized,
            ModelFaults.Describe(Endpoint(status, string.Empty)));
    }

    [Fact]
    public void EachKindOfRefusalGetsItsOwnSentence()
    {
        Assert.Equal(ModelsText.StatusFaultNotFound, ModelFaults.Describe(Endpoint(404, string.Empty)));
        Assert.Equal(ModelsText.StatusFaultThrottled, ModelFaults.Describe(Endpoint(429, string.Empty)));
        Assert.Equal(ModelsText.StatusFaultTimeout, ModelFaults.Describe(Endpoint(408, string.Empty)));
        Assert.Equal(ModelsText.StatusFaultServer(503), ModelFaults.Describe(Endpoint(503, string.Empty)));
        Assert.Equal(ModelsText.StatusFaultRejected(400), ModelFaults.Describe(Endpoint(400, string.Empty)));
    }

    [Fact]
    public void TheEndpointsOwnWordsRideAlongAfterTheCategory()
    {
        Assert.Equal(
            ModelsText.StatusWithDetail(ModelsText.StatusFaultServer(503), "当前分组上游负载已饱和，请稍后再试"),
            ModelFaults.Describe(Endpoint(503, "当前分组上游负载已饱和，请稍后再试")));
    }

    [Fact]
    public void AStatusCarriedOnlyBySdkTypesStillLandsInTheRightCategory()
    {
        Assert.Equal(
            ModelsText.StatusFaultThrottled,
            ModelFaults.Describe(new ClientResultException("Service request failed.", new ThrottledReply())));

        Assert.Equal(
            ModelsText.StatusFaultUnauthorized,
            ModelFaults.Describe(new HttpRequestException("密钥被拒", null, HttpStatusCode.Unauthorized)));
    }

    [Fact]
    public void EveryTransportBreakdownNamesWhatBrokeRatherThanSayingItFailed()
    {
        Assert.Equal(ModelsText.StatusFaultDns, Transport(HttpRequestError.NameResolutionError));
        Assert.Equal(ModelsText.StatusFaultConnect, Transport(HttpRequestError.ConnectionError));
        Assert.Equal(ModelsText.StatusFaultTls, Transport(HttpRequestError.SecureConnectionError));
        Assert.Equal(ModelsText.StatusFaultProxy, Transport(HttpRequestError.ProxyTunnelError));
        Assert.Equal(ModelsText.StatusFaultDropped, Transport(HttpRequestError.ResponseEnded));
    }

    [Fact]
    public void AConnectionCutWithoutAnyHttpWrapperIsStillCalledOutAsADrop()
    {
        Assert.Equal(
            ModelsText.StatusFaultDropped,
            ModelFaults.Describe(new IOException("连接被重置", new SocketException(10054))));
    }

    [Fact]
    public async Task AToolsOwnFailureIsNeverBlamedOnTheModelOrTheNetwork()
    {
        Exception? failure = await Record.ExceptionAsync(() => ModelFailover.InvokeToolAsync(
            new Microsoft.Extensions.AI.FunctionInvocationContext
            {
                Function = Microsoft.Extensions.AI.AIFunctionFactory.Create(
                    new Func<string>(() => throw new HttpRequestException("书源站点连不上")),
                    "FetchSource")
            },
            TestContext.Current.CancellationToken).AsTask());

        Assert.NotNull(failure);
        Assert.Equal(ModelsText.StatusFaultTool, ModelFaults.Describe(failure));
    }

    [Fact]
    public void AnUnrecognizedFailurePointsAtTheLogInsteadOfShowingEnglishInternals()
    {
        Assert.Equal(
            ModelsText.StatusFaultUnknown,
            ModelFaults.Describe(new InvalidOperationException("Sequence contains no elements")));
    }

    [Fact]
    public void AnExhaustedPurposeSaysWhichTierRanOutAndWhy()
    {
        Assert.Equal(
            ModelsText.StatusPrimaryOnlyFailedCause(
                ModelPurposes.Describe(ModelPurpose.Structured),
                ModelsText.StatusFaultThrottled),
            ModelFaults.Exhausted(ModelPurpose.Structured, false, Endpoint(429, string.Empty)).Message);

        Assert.Equal(
            ModelsText.StatusBothFailedCause(
                ModelPurposes.Describe(ModelPurpose.Chat),
                ModelsText.StatusFaultConnect),
            ModelFaults.Exhausted(ModelPurpose.Chat, true, Broken(HttpRequestError.ConnectionError)).Message);

        Assert.Equal(
            ModelsText.StatusPrimaryOnlyFailedCause(
                ModelPurposes.Describe(ModelPurpose.Chat),
                ModelsText.StatusFaultUnknown),
            ModelFaults.Exhausted(ModelPurpose.Chat, false, null).Message);
    }

    [Fact]
    public void TheEndpointsReplyIsUnwrappedCondensedAndStrippedOfTheKey()
    {
        Assert.Equal(
            "model not found for key ***",
            ModelFaults.Quote("{\"error\":{\"message\":\"model not found for key " + Key + "\"}}", Key));

        Assert.Equal("请求过于频繁", ModelFaults.Quote("{\"error\":\"请求过于频繁\"}", Key));
        Assert.Equal("配额用尽", ModelFaults.Quote("{\"error\":[{\"message\":\"配额用尽\"}]}", Key));
        Assert.Equal("余额不足", ModelFaults.Quote("{\"message\":\"余额不足\"}", Key));
        Assert.Equal("端点炸了 请稍后", ModelFaults.Quote("端点炸了\n请稍后", Key));
        Assert.Equal(string.Empty, ModelFaults.Quote("<!DOCTYPE html><html>Just a moment</html>", Key));
        Assert.Equal(string.Empty, ModelFaults.Quote("   ", Key));
        Assert.Equal(ModelFaults.DetailLimit, ModelFaults.Quote(new string('长', 400), Key).Length);
    }

    private static string Transport(HttpRequestError error)
    {
        return ModelFaults.Describe(Broken(error));
    }

    private static Exception Broken(HttpRequestError error)
    {
        return new HttpRequestException(error, "transport");
    }

    private static ModelEndpointException Endpoint(int status, string detail)
    {
        return new ModelEndpointException((HttpStatusCode)status, detail, new InvalidOperationException("原始"));
    }

    private sealed class ThrottledReply : PipelineResponse
    {
        public override int Status => (int)HttpStatusCode.TooManyRequests;

        public override string ReasonPhrase => "Too Many Requests";

        public override Stream? ContentStream { get; set; }

        public override BinaryData Content => BinaryData.FromString(string.Empty);

        protected override PipelineResponseHeaders HeadersCore => throw new NotSupportedException();

        public override BinaryData BufferContent(System.Threading.CancellationToken cancellationToken = default)
        {
            return Content;
        }

        public override ValueTask<BinaryData> BufferContentAsync(
            System.Threading.CancellationToken cancellationToken = default)
        {
            return ValueTask.FromResult(Content);
        }

        public override void Dispose()
        {
        }
    }
}
