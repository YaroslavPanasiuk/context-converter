using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;

namespace ContextConverter.Core.Presentations;

/// <summary>Downloads and installs LibreOffice, only after the user has agreed. This is the app's only use of the network.</summary>
public sealed class LibreOfficeSetup(HttpClient client, string sha256 = LibreOfficeSetup.KnownHash)
{
    public const int Megabytes = 376;

    // To update: change the version, and take the hash from the winget manifest for TheDocumentFoundation.LibreOffice.
    private const string KnownHash = "ee44cbdb322e78eb730ccc4f6a3363443f71918b8ac7970dd3297a44da4588db";
    private static readonly string[] Addresses =
    [
        "https://download.documentfoundation.org/libreoffice/stable/26.8.4/win/x86_64/LibreOffice_26.8.4_Win_x86-64.msi",
        // Versions leave the first address when they are replaced, and stay at this one.
        "https://downloadarchive.documentfoundation.org/libreoffice/old/26.8.4.1/win/x86_64/LibreOffice_26.8.4.1_Win_x86-64.msi",
    ];

    /// <returns>False if the user refused Windows' permission prompt or cancelled the installer.</returns>
    public async Task<bool> RunAsync(IProgress<double> progress, CancellationToken ct)
    {
        var folder = Directory.CreateTempSubdirectory("ContextConverter-").FullName;
        try
        {
            var installer = Path.Combine(folder, "LibreOffice.msi");
            await DownloadAsync(installer, progress, ct);
            using var _ = new FileStream(installer, FileMode.Open, FileAccess.Read, FileShare.Read); // no changes after the check
            return await InstallAsync(installer);
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    public async Task DownloadAsync(string target, IProgress<double> progress, CancellationToken ct)
    {
        try
        {
            using var response = await FirstWorkingAsync(ct);
            var total = response.Content.Headers.ContentLength ?? Megabytes * 1_000_000L;
            await using var source = await response.Content.ReadAsStreamAsync(ct);
            await using var file = File.Create(target);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[1 << 17];
            long done = 0;
            for (int read; (read = await source.ReadAsync(buffer, ct)) > 0;)
            {
                hash.AppendData(buffer, 0, read);
                await file.WriteAsync(buffer.AsMemory(0, read), ct);
                progress.Report(Math.Min(1, (double)(done += read) / total));
            }
            if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(sha256, StringComparison.OrdinalIgnoreCase))
                throw new ConversionException("The LibreOffice download was damaged. Please try again.");
        }
        catch (HttpRequestException e)
        {
            throw new ConversionException("Couldn't download LibreOffice. Please check your internet connection.", e);
        }
    }

    private async Task<HttpResponseMessage> FirstWorkingAsync(CancellationToken ct)
    {
        HttpRequestException? problem = null;
        foreach (var address in Addresses)
        {
            try
            {
                var response = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, ct);
                if (response.IsSuccessStatusCode) return response;
                problem = new($"{address} answered {(int)response.StatusCode}");
                response.Dispose();
            }
            catch (HttpRequestException e) { problem = e; }
        }
        throw problem!;
    }

    private static async Task<bool> InstallAsync(string installer)
    {
        const int success = 0, successRestartLater = 3010;
        // Leaves PowerPoint, Word and Excel files opening in whatever opens them now.
        var start = new ProcessStartInfo("msiexec.exe", $"/i \"{installer}\" /passive /norestart REGISTER_NO_MSO_TYPES=1 CREATEDESKTOPLINK=0")
            { UseShellExecute = true, Verb = "runas" };
        try
        {
            using var process = Process.Start(start)!;
            await process.WaitForExitAsync();
            return process.ExitCode is success or successRestartLater;
        }
        catch (Win32Exception) { return false; } // the permission prompt was refused
    }
}
