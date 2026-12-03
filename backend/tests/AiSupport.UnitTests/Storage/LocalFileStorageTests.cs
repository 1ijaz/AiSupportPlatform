using AiSupport.Api.Common.Storage;
using Microsoft.Extensions.Options;

namespace AiSupport.UnitTests.Storage;

// Real files in a temp folder (fast, no Docker), deleted after each test.
public sealed class LocalFileStorageTests : IDisposable
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "aisupport-storage-tests", Guid.NewGuid().ToString("N"));
    private readonly LocalFileStorage _storage;

    public LocalFileStorageTests() =>
        _storage = new LocalFileStorage(Options.Create(new StorageSettings { RootPath = _root }));

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task Save_then_read_round_trips_the_bytes()
    {
        await _storage.SaveAsync("business/doc.txt", new MemoryStream("hello"u8.ToArray()), _ct);

        await using var read = await _storage.OpenReadAsync("business/doc.txt", _ct);
        using var reader = new StreamReader(read);
        Assert.Equal("hello", await reader.ReadToEndAsync(_ct));
        Assert.False(File.Exists(Path.Combine(_root, "business", "doc.txt.partial")));   // temp file renamed away
    }

    [Fact]
    public async Task File_can_be_deleted_while_a_reader_has_it_open()
    {
        // Regression: a background job reading the file must not block the user's delete (Windows file locking).
        await _storage.SaveAsync("b/doc.pdf", new MemoryStream("%PDF-"u8.ToArray()), _ct);
        await using var openForReading = await _storage.OpenReadAsync("b/doc.pdf", _ct);

        await _storage.DeleteAsync("b/doc.pdf", _ct);

        Assert.False(File.Exists(Path.Combine(_root, "b", "doc.pdf")));
    }

    [Fact]
    public async Task Deleting_a_missing_file_is_not_an_error()
    {
        await _storage.DeleteAsync("b/never-existed.txt", _ct);
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("b/../../outside.txt")]
    [InlineData("..\\outside.txt")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("/etc/passwd")]
    [InlineData("B/UPPER.TXT")]   // our keys are lowercase; anything else didn't come from us
    public async Task Keys_that_could_escape_the_root_are_refused(string key)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _storage.SaveAsync(key, new MemoryStream([1]), _ct));
        await Assert.ThrowsAsync<ArgumentException>(() => _storage.OpenReadAsync(key, _ct));
    }
}
