using System.Net.Http;

namespace TY.Framework.Common.Contracts;

public interface IHttpAccess
{
    HttpClient Create();

    HttpClient CreateStreaming();

    HttpClient CreateNonRedirecting();

    HttpClient CreateTrusted();
}
