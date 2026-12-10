#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Uwp.Cli;
using Uwp.Runtime.Hosting;
using Uwp.Runtime.Player;
using UnityEngine;

namespace Uwp.Formats.Tests;

public sealed class PlayAudioTests
{
    private const string Boxgame = "www.kongregate.com__boxgame.unity3d";

    [Fact]
    public void HelpListsPlayMute()
    {
        using var output = new StringWriter();
        Assert.Equal(0, CliApp.Run(new[] { "--help" }, output, TextWriter.Null));
        Assert.Contains("[--mute]", output.ToString());
    }

    [Fact]
    public void PlayHelpWorksAfterBundleArgument()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, CliApp.Run(new[] { "play", "ignored.unity3d", "--help" }, output, error));
        Assert.Contains("Usage: uwp play", output.ToString());
        Assert.Empty(error.ToString());
    }

    [Theory]
    [InlineData("play", false, 1)]
    [InlineData("play", true, 0)]
    [InlineData("screenshot", false, 0)]
    [InlineData("run-headless", false, 0)]
    public void OnlyUnmutedPlayOpensAudioAndDisposesOnBootFailure(string command, bool mute, int expectedOpens)
    {
        string path = Path.Combine(Path.GetTempPath(), $"uwp-audio-{Guid.NewGuid():N}.unity3d");
        File.WriteAllBytes(path, SyntheticBundleBuilder.BuildUnityFsBundle(
            "UnityFS", 6, "2019.4.40f1", "2019.4.40f1", [("placeholder", new byte[] { 0 }, 0u)]));
        var backend = new RecordingBackend();
        IAudioBackend previous = AudioRuntime.Backend;
        int opens = 0;
        using var log = new StringWriter();
        try
        {
            string[] args = mute ? [command, path, "--mute"] : [command, path];
            int result = CliApp.Run(args, TextWriter.Null, log, _ => { opens++; return backend; });
            // The fixture has no level, so boot fails before a window can open.
            Assert.Equal(1, result);
            Assert.Contains("boot failed", log.ToString());
            Assert.Equal(expectedOpens, opens);
            Assert.Equal(expectedOpens, backend.DisposeCalls);
            Assert.Same(previous, AudioRuntime.Backend);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingDeviceOrNativeLibraryFallsBackWithOneLogLine(bool missingLibrary)
    {
        IAudioBackend previous = AudioRuntime.Backend;
        using var log = new StringWriter();
        using (AudioSession.Start(() => missingLibrary
                   ? throw new DllNotFoundException("missing OpenAL\nloader details") : null, log))
        {
            Assert.IsType<NullAudioBackend>(AudioRuntime.Backend);
        }
        Assert.Same(previous, AudioRuntime.Backend);
        string line = Assert.Single(log.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains("continuing silently", line);
        Assert.Contains(missingLibrary ? "missing OpenAL" : "no device or context", line);
    }

    [Fact]
    public void NormalExitRestoresBackendAndDisposesOwnedDeviceOnce()
    {
        var backend = new RecordingBackend();
        IAudioBackend previous = AudioRuntime.Backend;
        var session = AudioSession.Start(() => backend, TextWriter.Null);
        using (session)
        {
            Assert.Same(backend, AudioRuntime.Backend);
            Assert.Equal(0, backend.DisposeCalls);
        }
        session.Dispose();
        Assert.Same(previous, AudioRuntime.Backend);
        Assert.Equal(1, backend.DisposeCalls);
    }

    [SkippableFact]
    public void OpenALPlaysDecodedBoxgameClipWhenDeviceAvailable()
    {
        string path = TestBundles.Require(Boxgame);
        var trace = new List<string>();
        using var backend = new Uwp.Backend.OpenAL.OpenALAudioBackend(trace.Add);
        Skip.IfNot(backend.IsAvailable, $"OpenAL unavailable: {backend.FailureReason}");

        AudioClip clip = RecordBoxgamePlay(path).Clips.First(c => c.name == "stepA");
        Assert.True(clip.samples > 0);
        // Loop the short effect so it cannot finish before native state is sampled on a slow runner.
        var owner = new GameObject("OpenAL BOXGAME smoke test");
        AudioSource source = owner.AddComponent<AudioSource>();
        source.clip = clip;
        source.loop = true;
        using var session = AudioSession.Start(() => backend, TextWriter.Null);
        try
        {
            source.Play();
            for (int i = 0; i < 3; i++) backend.Tick(1f / 60f);
            Assert.Equal(3, trace.Count(line => line.EndsWith("playing=1, started=1 total", StringComparison.Ordinal)));
            Assert.Contains(trace, line => line.EndsWith("started clip 'stepA'", StringComparison.Ordinal));
        }
        finally
        {
            source.Stop();
            UnityEngine.Object.DestroyImmediate(owner);
        }
    }

    [SkippableFact]
    public void BoxgameStartingPlaySendsDecodedClipToAudioBackend()
    {
        var backend = RecordBoxgamePlay(TestBundles.Require(Boxgame));
        Assert.Contains(backend.Clips, clip => clip.name == "stepA" && clip.samples > 0
            && clip.RawData.Any(sample => sample != 0f));
    }

    private static RecordingBackend RecordBoxgamePlay(string path)
    {
        var backend = new RecordingBackend();
        IAudioBackend previous = AudioRuntime.Backend;
        try
        {
            AudioRuntime.Backend = backend;
            var loader = TestBundles.NewLoader(path, new MonoBehaviourHydrator(), log: null);
            var loop = new PlayerLoop(new PlayerOptions
            {
                KeyPresses = new[]
                {
                    new ScriptedKeyPress(KeyCode.Return, 391, 6),
                    new ScriptedKeyPress(KeyCode.Return, 403, 6),
                },
            });
            loop.Boot(loader);
            loop.Run(600);
            Assert.Equal(0, loop.Report().ExceptionTotal);
            return backend;
        }
        finally
        {
            AudioRuntime.Backend = previous;
        }
    }

    private sealed class RecordingBackend : IAudioBackend, IDisposable
    {
        public List<AudioClip> Clips { get; } = new();
        public int DisposeCalls { get; private set; }
        public void Start(AudioSource source) => Clips.Add(source.clip);
        public void PlayOneShot(AudioClip clip, float volume, Vector3 position, bool hasPosition) => Clips.Add(clip);
        public void Stop(AudioSource source) { }
        public void Pause(AudioSource source) { }
        public void Resume(AudioSource source) { }
        public void UpdateSource(AudioSource source) { }
        public void UpdateListener(Vector3 position, Vector3 forward, Vector3 up, float volume, bool pause) { }
        public void Tick(float dt) { }
        public void Dispose() => DisposeCalls++;
    }
}
