using Whisper.net;

internal static class LocalTranscriber
{
    public static async Task<string> ReadAsync(string modelPath, Stream wav, CancellationToken cancellationToken)
    {
        if (!File.Exists(modelPath))
            throw new FileNotFoundException("Das lokale Whisper-Modell ggml-tiny.bin fehlt.");
        using var factory = WhisperFactory.FromPath(modelPath);
        using var processor = factory.CreateBuilder().WithLanguage("auto").Build();
        var segments = new List<string>();
        await foreach (var segment in processor.ProcessAsync(wav, cancellationToken))
        {
            if (!string.IsNullOrWhiteSpace(segment.Text)) segments.Add(segment.Text.Trim());
        }
        return string.Join(" ", segments);
    }
}

