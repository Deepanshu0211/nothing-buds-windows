using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Channels;
using Whisper.net;

namespace NothingBuds.Services;

internal static class LocalModels
{
    internal static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NothingBuds", "Models2");
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(8) };
    internal static async Task<string> Fetch(string name, string uri, string? digest, long length, CancellationToken token)
    {
        Directory.CreateDirectory(Root);
        string path = Path.Combine(Root, name);
        async Task<bool> Valid(string file)
        {
            if (!File.Exists(file)) return false;
            using var input = File.OpenRead(file);
            return (length == 0 || input.Length == length) && (digest == null || Convert.ToBase64String(await SHA256.HashDataAsync(input, token)) == digest);
        }
        if (await Valid(path)) return path;
        string temp = path + "." + Guid.NewGuid();
        try
        {
            using var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            await using (var output = File.Create(temp))
            {
                using var input = await response.Content.ReadAsStreamAsync(token);
                var block = new byte[81920]; int read;
                while ((read = await input.ReadAsync(block, token)) > 0)
                {
                    if (output.Length + read > (length > 0 ? length : 20000000)) throw new InvalidDataException();
                    await output.WriteAsync(block.AsMemory(0, read), token);
                }
            }
            if (!await Valid(temp)) throw new InvalidDataException("Invalid model");
            File.Move(temp, path, true); return path;
        }
        finally { File.Delete(temp); }
    }
}

internal sealed class CaptionStream : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly Channel<float[]> chunks = Channel.CreateBounded<float[]>(new BoundedChannelOptions(2) { FullMode = BoundedChannelFullMode.DropOldest });
    private float[] samples = new float[64000];
    private int phase, n, frames;
    private float sum;
    private double energy;
    internal void Push(float mono, int rate)
    {
        if (stop.IsCancellationRequested) return;
        sum += mono; frames++;
        phase += 16000;
        while (phase >= rate)
        {
            float x = frames == 0 ? mono : sum / frames;
            samples[n++] = x; energy += x * x; sum = 0; frames = 0; phase -= rate;
            if (n < samples.Length) continue;
            if (energy / n > .00001) { chunks.Writer.TryWrite(samples); samples = new float[64000]; }
            n = 0; energy = 0;
        }
    }
    internal async Task Run(bool translate, Action<string> show)
    {
        var token = stop.Token;
        string path = await LocalModels.Fetch("tiny.bin", "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-tiny.bin",
            Convert.ToBase64String(Convert.FromHexString("be07e048e1e599ad46341c8d2a135645097a538221678b7acdd1b1919c6e1b21")), 77691713, token);
        token.ThrowIfCancellationRequested();
        using var factory = WhisperFactory.FromPath(path);
        var builder = factory.CreateBuilder().WithLanguage("auto").WithThreads(Math.Clamp(Environment.ProcessorCount / 3, 1, 4)).WithNoContext();
        if (translate) builder.WithTranslate();
        using var decoder = builder.Build();
        show("Listening to Studio audio");
        await foreach (var chunk in chunks.Reader.ReadAllAsync(token))
        {
            var text = new System.Text.StringBuilder();
            await foreach (var part in decoder.ProcessAsync(chunk.AsMemory(), token)) text.Append(part.Text);
            if (text.Length > 0) show(text.ToString().Trim());
        }
    }
    public void Dispose() { stop.Cancel(); chunks.Writer.TryComplete(); }
}
