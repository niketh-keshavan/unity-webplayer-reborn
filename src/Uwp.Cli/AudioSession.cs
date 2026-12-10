#nullable enable

using System;
using System.IO;
using Uwp.Backend.OpenAL;
using UnityEngine;

namespace Uwp.Cli;

/// <summary>Installs a backend for one run, restoring the previous backend before disposing the owned backend.</summary>
internal sealed class AudioSession : IDisposable
{
    private readonly IAudioBackend _previous;
    private readonly IDisposable? _owned;
    private bool _disposed;

    private AudioSession(IAudioBackend? backend)
    {
        _previous = AudioRuntime.Backend;
        _owned = backend as IDisposable;
        AudioRuntime.Backend = backend ?? new NullAudioBackend();
    }

    internal static AudioSession Start(Func<IAudioBackend?>? openAudio, TextWriter log)
    {
        if (openAudio is null) return new AudioSession(null);

        IAudioBackend? backend;
        string reason = "no device or context available";
        try
        {
            backend = openAudio();
        }
        // Injected audio factories may surface native-loader exceptions directly; OpenALAudioBackend itself records them as FailureReason.
        catch (Exception ex) when (ex is InvalidOperationException or DllNotFoundException or EntryPointNotFoundException
                                   or BadImageFormatException or NotSupportedException or FileNotFoundException)
        {
            backend = null;
            reason = ex.Message.ReplaceLineEndings(" ");
        }

        var session = new AudioSession(backend);
        try
        {
            log.WriteLine(backend is null
                ? $"[audio] OpenAL unavailable ({reason}); continuing silently."
                : "[audio] OpenAL device and context opened.");
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    internal static IAudioBackend OpenAL(Action<string>? trace)
    {
        var backend = new OpenALAudioBackend(trace);
        if (backend.IsAvailable) return backend;

        backend.Dispose();
        throw new InvalidOperationException(backend.FailureReason ?? "no device or context available");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        AudioRuntime.Backend = _previous;
        _owned?.Dispose();
    }
}
