using System.Net;
using System.Security.Cryptography;
using ContextConverter.Core;
using ContextConverter.Core.Presentations;

namespace ContextConverter.Tests;

/// <summary>Uses a pretend server. Nothing is downloaded or installed.</summary>
public sealed class LibreOfficeSetupTests : IDisposable
{
    private static readonly byte[] File = RandomNumberGenerator.GetBytes(500_000);
    private readonly TempFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private sealed class Server(Func<Uri, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(request.RequestUri!.Host);
            return Task.FromResult(answer(request.RequestUri));
        }
    }

    private static LibreOfficeSetup Setup(Server server, byte[] expected) =>
        new(new HttpClient(server), Convert.ToHexString(SHA256.HashData(expected)));

    private static HttpResponseMessage Ok() => new(HttpStatusCode.OK) { Content = new ByteArrayContent(File) };

    [Fact]
    public async Task Falls_back_to_the_archive_when_the_version_has_moved()
    {
        var server = new Server(u => u.Host.StartsWith("downloadarchive") ? Ok() : new(HttpStatusCode.NotFound));
        await Setup(server, File).DownloadAsync(_folder.File("lo.msi"), new Progress<double>(), default);
        Assert.Equal(File, System.IO.File.ReadAllBytes(_folder.File("lo.msi")));
        Assert.Equal(["download.documentfoundation.org", "downloadarchive.documentfoundation.org"], server.Asked);
    }

    [Fact]
    public async Task A_file_that_is_not_the_expected_one_is_refused()
    {
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            Setup(new(_ => Ok()), [1, 2, 3]).DownloadAsync(_folder.File("lo.msi"), new Progress<double>(), default));
        Assert.Equal("The LibreOffice download was damaged. Please try again.", error.Message);
    }

    [Fact]
    public async Task No_connection_gives_a_plain_error()
    {
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            Setup(new(_ => throw new HttpRequestException("no route")), File).DownloadAsync(_folder.File("lo.msi"), new Progress<double>(), default));
        Assert.Equal("Couldn't download LibreOffice. Please check your internet connection.", error.Message);
    }
}
