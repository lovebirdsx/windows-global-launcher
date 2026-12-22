using System.Runtime.InteropServices;
using CommandLauncher;
using Xunit;

namespace WindowsGlobalLauncher.Tests;

public class ClipboardWriterTests
{
    [Fact]
    public void WriteWithRetry_RetriesTransientExternalException()
    {
        int attempts = 0;
        ClipboardWriter.WriteWithRetry(() =>
        {
            attempts++;
            if (attempts < 3)
                throw new COMException("OpenClipboard 失败", unchecked((int)0x800401D0));
        }, retryCount: 3, retryDelayMs: 0);

        Assert.Equal(3, attempts);
    }

    [Fact]
    public void WriteWithRetry_ThrowsWhenRetriesExhausted()
    {
        int attempts = 0;
        Assert.Throws<COMException>(() =>
            ClipboardWriter.WriteWithRetry(() =>
            {
                attempts++;
                throw new COMException("OpenClipboard 失败", unchecked((int)0x800401D0));
            }, retryCount: 3, retryDelayMs: 0));

        Assert.Equal(3, attempts);
    }
}
