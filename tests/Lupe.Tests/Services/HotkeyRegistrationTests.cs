// SPDX-License-Identifier: MIT
using System.Collections.Concurrent;
using Lupe.Core.Model;
using Lupe.Core.Platform;
using Lupe.Services;

namespace Lupe.Tests.Services;

/// <summary>
/// An- und Abmelden des globalen Tastenkürzels, wenn das Anmelden dauert (Wayland-Portal): Der Aufrufer wartet nicht, und
/// überholte Anmeldungen werden freigegeben. Der Test-Thread spielt den Oberflächen-Thread.
/// </summary>
public sealed class HotkeyRegistrationTests
{
    private static readonly Hotkey First = new(true, true, false, false, 0x4B);
    private static readonly Hotkey Second = new(true, true, false, false, 0x4C);

    /// <summary>Nur Obergrenze für den Fehlerfall: Unter Last kommt der Thread-Pool der CI-Runner erst nach Sekunden dran.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private readonly BlockingCollection<Action> _posted = [];
    private readonly List<string> _status = [];

    private HotkeyRegistration Create() => new(_posted.Add);

    private void Register(HotkeyRegistration registration, FakeProvider provider, Hotkey hotkey, Action? pressed = null) =>
        registration.Register(provider, hotkey, pressed ?? (() => { }), (active, error) => _status.Add($"{(char)hotkey.Key}:{active}:{error}"));

    /// <summary>Führt die nächste Rückmeldung aus dem Hintergrund aus.</summary>
    private void RunNextPosted()
    {
        Assert.True(_posted.TryTake(out var action, Patience), "Es kam keine Rückmeldung.");
        action();
    }

    [Fact]
    public void Langsames_Anmelden_haelt_den_Aufrufer_nicht_auf()
    {
        var provider = new FakeProvider(slow: true);
        using var registration = Create();
        int presses = 0;

        Register(registration, provider, First, () => presses++);
        Assert.Equal(0, provider.Returned); // Der Desktop fragt noch, der Aufruf ist trotzdem zurück
        Assert.False(registration.IsRegistered);
        Assert.Equal(["K:False:"], _status);

        provider.Answer(First);
        RunNextPosted();
        Assert.True(registration.IsRegistered);
        Assert.Equal(["K:False:", "K:True:"], _status);
        provider.Hotkeys[First].Press();
        Assert.Equal(1, presses);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Bei_zwei_Anmeldungen_gewinnt_die_letzte(bool firstAnsweredFirst)
    {
        var provider = new FakeProvider(slow: true);
        using var registration = Create();
        int presses = 0;
        Register(registration, provider, First, () => presses += 100);
        Register(registration, provider, Second, () => presses++);

        foreach (var hotkey in firstAnsweredFirst ? new[] { First, Second } : [Second, First])
        {
            provider.Answer(hotkey);
            RunNextPosted();
        }

        Assert.True(registration.IsRegistered);
        Assert.Equal(["K:False:", "L:False:", "L:True:"], _status);
        Assert.True(SpinWait.SpinUntil(() => provider.Hotkeys[First].Disposed, Patience), "Die überholte Anmeldung blieb bestehen.");
        Assert.False(provider.Hotkeys[Second].Disposed);
        provider.Hotkeys[First].Press();
        provider.Hotkeys[Second].Press();
        Assert.Equal(1, presses);
    }

    [Fact]
    public void Abmelden_waehrend_der_Anmeldung_gibt_das_Ergebnis_frei()
    {
        var provider = new FakeProvider(slow: true);
        using var registration = Create();
        Register(registration, provider, First);
        registration.Release(); // z. B. Aufnahme eines neuen Kürzels
        provider.Answer(First);
        RunNextPosted();
        Assert.False(registration.IsRegistered);
        Assert.Equal(["K:False:"], _status);
        Assert.True(SpinWait.SpinUntil(() => provider.Hotkeys[First].Disposed, Patience));
    }

    [Fact]
    public void Schnelles_Anmelden_laeuft_auf_dem_Thread_des_Aufrufers_und_meldet_das_alte_vorher_ab()
    {
        // Windows und macOS brauchen den Oberflächen-Thread
        var provider = new FakeProvider(slow: false);
        using var registration = Create();
        Register(registration, provider, First);
        provider.BeforeRegister = () => Assert.True(provider.Hotkeys[First].Disposed);
        Register(registration, provider, Second);

        Assert.Empty(_posted);
        Assert.Equal(["K:True:", "L:True:"], _status);
        Assert.All(provider.Threads, thread => Assert.Equal(Environment.CurrentManagedThreadId, thread));

        registration.Dispose();
        Assert.True(provider.Hotkeys[Second].Disposed);
        Assert.False(registration.IsRegistered);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Gescheiterte_Anmeldung_nennt_den_Grund(bool throws)
    {
        var provider = new FakeProvider(slow: false) { Error = "belegt", Throws = throws };
        using var registration = Create();
        Register(registration, provider, First);
        Assert.False(registration.IsRegistered);
        Assert.Equal(throws ? "K:False:Das Tastenkürzel Strg+Alt+K ließ sich nicht anmelden: belegt" : "K:False:belegt", Assert.Single(_status));
    }

    private sealed class FakeHotkey(string? error) : IGlobalHotkey
    {
        private volatile bool _disposed;
        public event EventHandler? Pressed;
        public bool IsRegistered => error is null;
        public string? Error => error;
        public bool Disposed => _disposed;
        public void Dispose() => _disposed = true;
        public void Press() => Pressed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Anbieter, der (langsam) erst mit <see cref="Answer"/> zurückkehrt, spätestens nach <see cref="Patience"/>.</summary>
    private sealed class FakeProvider(bool slow) : IGlobalHotkeyProvider
    {
        private readonly ConcurrentDictionary<Hotkey, ManualResetEventSlim> _answers = new();
        private int _returned;

        public ConcurrentDictionary<Hotkey, FakeHotkey> Hotkeys { get; } = new();
        public ConcurrentQueue<int> Threads { get; } = new();
        public Action? BeforeRegister { get; set; }
        public string? Error { get; init; }
        public bool Throws { get; init; }
        public int Returned => Volatile.Read(ref _returned);

        public string? UnsupportedReason => null;
        public bool RegistersSlowly => slow;

        public void Answer(Hotkey hotkey) => Gate(hotkey).Set();

        private ManualResetEventSlim Gate(Hotkey hotkey) => _answers.GetOrAdd(hotkey, _ => new ManualResetEventSlim());

        public IGlobalHotkey Register(Hotkey hotkey)
        {
            BeforeRegister?.Invoke();
            Threads.Enqueue(Environment.CurrentManagedThreadId);
            if (slow) Gate(hotkey).Wait(Patience);
            if (Throws) throw new InvalidOperationException(Error);
            var registered = new FakeHotkey(Error);
            Hotkeys[hotkey] = registered;
            Interlocked.Increment(ref _returned);
            return registered;
        }
    }
}
