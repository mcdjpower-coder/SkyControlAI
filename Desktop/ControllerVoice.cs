using System.Buffers.Binary;
using System.Text.RegularExpressions;
using NAudio.Wave;
using SherpaOnnx;

internal sealed class ControllerVoice
{
    public const string KokoroFolder = "kokoro-en-v0_19";
    public const string VoiceFolder = "vits-piper-en_US-ljspeech-medium";
    public const string CopilotFolder = "vits-piper-en_US-ryan-medium";
    public const string TourFolder = "vits-piper-de_DE-thorsten-medium";
    private readonly SemaphoreSlim queue = new(1, 1);
    private OfflineTts? loadedKokoro;

    public async Task SpeakAsync(string text, int device, CancellationToken cancellation, bool copilot = false, bool tour = false, int? speaker = null, bool radioFilter = false, float volume = 1)
    {
        if (device < 0) throw new InvalidOperationException("Wähle unter Audio und PTT ein Ausgabegerät.");
        await queue.WaitAsync(cancellation);
        try
        {
            var models = Path.Combine(AppContext.BaseDirectory, "models");
            var kokoro = Path.Combine(models, KokoroFolder);
            var pcm = await Task.Run(() => !tour && speaker is { } id && File.Exists(Path.Combine(kokoro, "model.onnx"))
                ? GenerateKokoro(loadedKokoro ??= OpenKokoro(kokoro), text, id, radioFilter)
                : Synthesize(Path.Combine(models, tour ? TourFolder : copilot ? CopilotFolder : VoiceFolder), text, copilot, tour, radioFilter),
                cancellation);
            cancellation.ThrowIfCancellationRequested();
            float gain = Math.Clamp(volume, 0, 1);
            if (gain < 1)
            {
                for (int offset = 0; offset < pcm.Bytes.Length; offset += sizeof(short))
                {
                    var sample = BinaryPrimitives.ReadInt16LittleEndian(pcm.Bytes.AsSpan(offset));
                    BinaryPrimitives.WriteInt16LittleEndian(pcm.Bytes.AsSpan(offset), (short)(sample * gain));
                }
            }
            using var wave = new RawSourceWaveStream(pcm.Bytes, 0, pcm.Bytes.Length, new WaveFormat(pcm.SampleRate, 16, 1));
            using var output = new WaveOutEvent { DeviceNumber = device };
            var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            output.PlaybackStopped += (_, args) =>
            {
                if (args.Exception is { } error) finished.TrySetException(error);
                else finished.TrySetResult();
            };
            output.Init(wave);

            output.Play();
            await finished.Task.WaitAsync(cancellation);
        }
        finally { queue.Release(); }
    }

    public void Shutdown()
    {
        _ = Task.Run(async () =>
        {
            await queue.WaitAsync();
            try
            {
                loadedKokoro?.Dispose();
                loadedKokoro = null;
            }
            finally { queue.Release(); }
        });
    }

    public static (byte[] Bytes, int SampleRate) Synthesize(string directory, string text, bool copilot = false, bool tour = false, bool radioFilter = false)
    {
        string model = Path.Combine(directory, tour ? "de_DE-thorsten-medium.onnx" : copilot ? "en_US-ryan-medium.onnx" : "en_US-ljspeech-medium.onnx");
        string tokens = Path.Combine(directory, "tokens.txt");
        string phonemes = Path.Combine(directory, "espeak-ng-data");
        if (!File.Exists(model) || !File.Exists(tokens) || !Directory.Exists(phonemes))
            throw new FileNotFoundException(tour ? "Das lokale Modell für die Tourstimme fehlt." : copilot ? "Das lokale Modell für die Copilot-Stimme fehlt." : "Das lokale Modell für die Lotsenstimme fehlt.");
        var config = new OfflineTtsConfig();
        config.Model.NumThreads = 2;
        config.Model.Vits.Model = model;
        config.Model.Vits.Tokens = tokens;
        config.Model.Vits.DataDir = phonemes;
        using var voice = new OfflineTts(config);
        return Generate(voice, tour ? text : ExpandCodes(text), copilot ? 1.04f : 1.0f, 0, !tour && radioFilter);
    }

    public static (byte[] Bytes, int SampleRate) SynthesizeKokoro(string directory, string text, int speaker, bool radioFilter)
    {
        using var voice = OpenKokoro(directory);
        return GenerateKokoro(voice, text, speaker, radioFilter);
    }

    private static OfflineTts OpenKokoro(string directory)
    {
        var config = new OfflineTtsConfig();
        config.Model.NumThreads = 4;
        config.Model.Kokoro.Model = Path.Combine(directory, "model.onnx");
        config.Model.Kokoro.Voices = Path.Combine(directory, "voices.bin");
        config.Model.Kokoro.Tokens = Path.Combine(directory, "tokens.txt");
        config.Model.Kokoro.DataDir = Path.Combine(directory, "espeak-ng-data");
        return new OfflineTts(config);
    }

    private static (byte[] Bytes, int SampleRate) GenerateKokoro(OfflineTts voice, string text, int speaker, bool radioFilter)
    {
        int id = Math.Clamp(speaker, 0, Math.Max(0, voice.NumSpeakers - 1));
        return Generate(voice, ExpandCodes(text), id >= 7 ? 1.09f : 1.04f, id, radioFilter);
    }

    private static (byte[] Bytes, int SampleRate) Generate(OfflineTts voice, string speech, float speed, int speaker, bool radioFilter)
    {
        var audio = voice.Generate(speech, speed, speaker);
        try
        {
            if (audio.NumSamples <= 0 || audio.SampleRate <= 0)
                throw new InvalidOperationException("Die Stimme hat kein Audiosignal erzeugt.");
            float[] samples = audio.Samples;
            byte[] pcm = new byte[samples.Length * sizeof(short)];
            float highState = 0, lowState = 0;
            float slow = 1 - MathF.Exp(-2 * MathF.PI * 270 / audio.SampleRate);
            float fast = 1 - MathF.Exp(-2 * MathF.PI * 3300 / audio.SampleRate);
            for (int i = 0; i < samples.Length; i++)
            {
                float sample = samples[i];
                if (radioFilter)
                {
                    highState += slow * (sample - highState);
                    lowState += fast * (sample - highState - lowState);
                    sample = 0.72f * lowState + 0.28f * sample;
                }
                short value = (short)(Math.Clamp(sample, -1f, 1f) * short.MaxValue);
                BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * sizeof(short)), value);
            }
            return (pcm, audio.SampleRate);
        }
        finally { audio.Dispose(); }
    }

    private static string ExpandCodes(string text)
    {
        string[] alphabet = ["Alpha", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot", "Golf", "Hotel",
            "India", "Juliet", "Kilo", "Lima", "Mike", "November", "Oscar", "Papa", "Quebec", "Romeo",
            "Sierra", "Tango", "Uniform", "Victor", "Whiskey", "X-ray", "Yankee", "Zulu"];
        string[] digits = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "niner"];
        text = Regex.Replace(text, @"(?i)\brunway\s+(\d{1,2})([LCR])?\b", match =>
        {
            string number = string.Join(" ", match.Groups[1].Value.Select(c => digits[c - '0']));
            string side = match.Groups[2].Value.ToUpperInvariant() switch { "L" => " left", "C" => " center", "R" => " right", _ => "" };
            return $"runway {number}{side}";
        });
        text = Regex.Replace(text, @"\b(1[12]\d|13[0-6])\.(\d{1,3})\b", match =>
            string.Join(" ", match.Groups[1].Value.Select(c => digits[c - '0'])) + " decimal " +
            string.Join(" ", match.Groups[2].Value.Select(c => digits[c - '0'])));
        text = Regex.Replace(text, @"\b(DLH|BAW|AFR|KLM|RYR|EZY|AAL|UAL|DAL)(\d{1,6})\b", match =>
        {
            string airline = match.Groups[1].Value switch
            {
                "DLH" => "Lufthansa", "BAW" => "Speedbird", "AFR" => "Air France", "KLM" => "K L M",
                "RYR" => "Ryanair", "EZY" => "Easy Jet", "AAL" => "American", "UAL" => "United", _ => "Delta"
            };
            return airline + " " + string.Join(" ", match.Groups[2].Value.Select(c => digits[c - '0']));
        });
        return Regex.Replace(text, @"\b[A-Z]{2,5}[0-9]{0,6}\b", match =>
            string.Join(" ", match.Value.Select(c => c <= '9' ? digits[c - '0'] : alphabet[c - 'A'])));
    }
}

