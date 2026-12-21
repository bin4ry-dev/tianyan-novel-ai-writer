using System;
using System.IO;
using System.Net;
using System.Net.Http;
using global::TY.Framework.Common.Contracts;
using Xunit;

namespace TY.Tests.Framework.Common.Contracts;

public class GenerationDiagnosticsTests
{
    [Theory]
    [InlineData(GenerationCause.ToolCallLimit)]
    [InlineData(GenerationCause.RepeatedToolCall)]
    [InlineData(GenerationCause.FirstResponseTimeout)]
    [InlineData(GenerationCause.Prerequisite)]
    public void 结构化事实可以完整往返而不依赖显示文案(GenerationCause cause)
    {
        GenerationDiagnostic diagnostic = new(cause) { Tool = "ReadEntry", Count = 16, Limit = 16, Detail = "已确认的前置事实" };
        Assert.Equal(diagnostic, GenerationDiagnostics.Unpack(GenerationDiagnostics.Pack(diagnostic)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("null")]
    [InlineData("{broken")]
    [InlineData("{\"Cause\":\"FutureCause\",\"Detail\":\"secret-value\"}")]
    [InlineData("{\"Cause\":999,\"Detail\":\"secret-value\"}")]
    public void 未知或损坏原因只返回未知不显示原始载荷(string packed)
    {
        GenerationDiagnostic diagnostic = GenerationDiagnostics.Unpack(packed);
        Assert.Equal(new(GenerationCause.Unknown), diagnostic);
        Assert.DoesNotContain("secret-value", GenerationDiagnostics.Pack(diagnostic), StringComparison.Ordinal);
    }

    [Fact]
    public void 显式空字段可以安全恢复()
    {
        GenerationDiagnostic diagnostic = GenerationDiagnostics.Unpack("""{"Cause":"NoReply","Tool":null,"Detail":null}""");
        Assert.Equal(new(GenerationCause.NoReply), diagnostic);
        Assert.Equal(new(GenerationCause.Unknown), GenerationDiagnostics.Unpack(null!));
    }

    [Theory]
    [InlineData("length", GenerationCause.OutputLimit)]
    [InlineData("max_tokens", GenerationCause.OutputLimit)]
    [InlineData("content_filter", GenerationCause.ContentFiltered)]
    [InlineData("safety", GenerationCause.ContentFiltered)]
    public void 厂商明确的结束码对应已知原因(string reason, GenerationCause cause)
    {
        Assert.Equal(cause, GenerationDiagnostics.Finished(reason)?.Cause);
        Assert.Null(GenerationDiagnostics.Finished("stop"));
        Assert.Null(GenerationDiagnostics.Finished("future_reason"));
    }

    [Fact]
    public void 异常分类沿内层与聚合查找并且从不转发消息()
    {
        Assert.Equal(GenerationCause.RequestTimeout,
            GenerationDiagnostics.FromException(new InvalidOperationException("secret-value", new TimeoutException("secret-value"))).Cause);
        Assert.Equal(GenerationCause.StorageFailure, GenerationDiagnostics.FromException(new IOException("secret-value")).Cause);
        Assert.Equal(GenerationCause.NetworkFailure, GenerationDiagnostics.FromException(new HttpRequestException("secret-value")).Cause);
        GenerationDiagnostic http = GenerationDiagnostics.FromException(new AggregateException(
            new InvalidOperationException("secret-value"),
            new HttpRequestException("secret-value", null, HttpStatusCode.Forbidden)));
        Assert.Equal(GenerationCause.ProviderFailure, http.Cause);
        Assert.Equal(403, http.Count);
        Assert.Empty(http.Detail);
        Assert.Equal(GenerationCause.Unknown, GenerationDiagnostics.FromException(new InvalidOperationException("超时或死循环secret-value")).Cause);
    }

    [Fact]
    public void 已知结构化来源优先于宽泛异常类型()
    {
        GenerationDiagnostic diagnostic = new(GenerationCause.FirstResponseTimeout) { Limit = 600 };
        Assert.Equal(diagnostic, GenerationDiagnostics.FromException(new DiagnosedTimeout(diagnostic)));
        Assert.Equal(diagnostic, GenerationDiagnostics.FromException(new IOException("secret-value", new DiagnosedTimeout(diagnostic))));
        Assert.Equal(diagnostic, GenerationDiagnostics.FromException(new AggregateException(new IOException("secret-value"), new DiagnosedTimeout(diagnostic))));
    }

    private sealed class DiagnosedTimeout(GenerationDiagnostic diagnostic) : TimeoutException("secret-value"), IGenerationDiagnosticSource
    {
        public GenerationDiagnostic Diagnostic => diagnostic;
    }
}
