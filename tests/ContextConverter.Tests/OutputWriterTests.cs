using System.Security.AccessControl;
using System.Security.Principal;
using ContextConverter.Core;

namespace ContextConverter.Tests;

public sealed class OutputWriterTests : IDisposable
{
    private readonly TempFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private Task<string> Write(string newName, string content = "new", CancellationToken ct = default) =>
        OutputWriter.WriteAsync(_folder.File("source.png"), newName, p => File.WriteAllTextAsync(p, content), ct);

    [Fact]
    public async Task Uses_the_plain_name_when_free()
    {
        Assert.Equal(_folder.File("a.jpg"), await Write("a.jpg"));
        Assert.Equal(["a.jpg"], _folder.Names());
    }

    [Fact]
    public async Task Never_overwrites_an_existing_file()
    {
        File.WriteAllText(_folder.File("a.jpg"), "old");
        Assert.Equal(_folder.File("a (2).jpg"), await Write("a.jpg"));
        Assert.Equal(_folder.File("a (3).jpg"), await Write("a.jpg"));
        Assert.Equal("old", File.ReadAllText(_folder.File("a.jpg")));
    }

    [Fact]
    public async Task Parallel_writes_to_one_name_all_survive()
    {
        var paths = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Task.Run(() => Write("a.jpg", i.ToString()))));
        Assert.Equal(20, paths.Distinct().Count());
        Assert.Equal(20, paths.Select(File.ReadAllText).Distinct().Count());
        Assert.Equal(20, _folder.Names().Length);
    }

    [Fact]
    public async Task A_failed_write_leaves_nothing()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => OutputWriter.WriteAsync(
            _folder.File("source.png"), "a.jpg",
            p => { File.WriteAllText(p, "half"); throw new InvalidOperationException(); }, default));
        Assert.Empty(_folder.Names());
    }

    [Fact]
    public async Task Cancelling_during_the_write_leaves_nothing()
    {
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => OutputWriter.WriteAsync(
            _folder.File("source.png"), "a.jpg",
            p => { File.WriteAllText(p, "whole"); cts.Cancel(); return Task.CompletedTask; }, cts.Token));
        Assert.Empty(_folder.Names());
    }

    [Fact]
    public async Task Folders_get_a_free_name_and_empty_ones_are_not_kept()
    {
        Task<string?> Fill(int files) => OutputWriter.WriteFolderAsync(_folder.File("deck.pptx"), "deck_images", p =>
        {
            for (var i = 0; i < files; i++) File.WriteAllText(Path.Combine(p, $"{i}.txt"), "x");
            return Task.CompletedTask;
        }, default);
        Assert.Null(await Fill(0));
        Assert.Empty(_folder.Names());
        Assert.Equal(_folder.File("deck_images"), await Fill(1));
        Assert.Equal(_folder.File("deck_images (2)"), await Fill(2));
        Assert.Equal(["deck_images", "deck_images (2)"], _folder.Names());
    }

    [Fact]
    public async Task A_read_only_folder_gives_a_plain_error()
    {
        var info = new DirectoryInfo(_folder.Path);
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!,
            FileSystemRights.CreateFiles | FileSystemRights.WriteData, AccessControlType.Deny);
        var acl = info.GetAccessControl();
        acl.AddAccessRule(rule);
        info.SetAccessControl(acl);
        try
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => Write("a.jpg"));
            Assert.Equal("Can't save to this folder. It may be read-only.", error.Message);
        }
        finally
        {
            acl.RemoveAccessRule(rule);
            info.SetAccessControl(acl);
        }
        Assert.Empty(_folder.Names());
    }
}
