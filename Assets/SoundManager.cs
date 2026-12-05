using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// Fully procedural audio synthesizer for Pig Game.
/// Generates all sound effects dynamically at runtime without requiring any external audio files.
/// </summary>
public class SoundManager : MonoBehaviour
{
    public static SoundManager Instance { get; private set; }

    public static float masterVolume = 1.0f;
    public static float sfxVolume = 1.0f;

    public const int VoiceLimit = 24;
    private const int WorldVoiceLimit = 20; // Four slots reserved for UI/local feedback.
    [Header("Hearing ranges (world meters)")]
    [Min(0.1f)] public float movementRange = 20f;
    [Min(0.1f)] public float combatRange = 35f;
    [Min(0.1f)] public float abilityRange = 50f;
    [Min(0.1f)] public float loudRange = 90f;

    private sealed class Voice
    {
        public AudioSource source;
        public PigFighter owner;
        public bool busy, ui;
        public float range, gain, importance;
        public double endsAt;
    }

    private readonly Voice[] voices = new Voice[VoiceLimit];
    // Audio never consumes UnityEngine.Random, including during clip synthesis or skipped sounds.
    private readonly System.Random audioRandom = new System.Random(73421);
    private AudioListener listener;
    public int ActiveVoices { get; private set; }
    public int PeakVoices { get; private set; }
    public long PlayedSounds { get; private set; }
    public long OutOfRangeSounds { get; private set; }
    public long DroppedSounds { get; private set; }
    public long StolenSounds { get; private set; }
    private Dictionary<string, AudioClip> clipCache = new Dictionary<string, AudioClip>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void AutoInit()
    {
        if (Instance != null) return;
        masterVolume = PlayerPrefs.GetFloat("PigGame_MasterVolume", 1.0f);
        sfxVolume = PlayerPrefs.GetFloat("PigGame_SfxVolume", 1.0f);

        GameObject soundObj = new GameObject("SoundManager");
        DontDestroyOnLoad(soundObj);
        Instance = soundObj.AddComponent<SoundManager>();
    }

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else if (Instance != this) { Destroy(gameObject); return; }

        var rolloff = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.05f, 1f), new Keyframe(1f, 0f));
        rolloff.preWrapMode = rolloff.postWrapMode = WrapMode.ClampForever;
        for (int i = 0; i < voices.Length; i++)
        {
            GameObject child = new GameObject("PooledAudio_" + i);
            child.transform.SetParent(transform, false);
            AudioSource source = child.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.dopplerLevel = 0f;
            source.rolloffMode = AudioRolloffMode.Custom;
            source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, rolloff);
            voices[i] = new Voice { source = source };
        }
        PrewarmClips();
    }

    private void PrewarmClips()
    {
        GetOrCreateClip("Jump", GenerateJumpSound);
        GetOrCreateClip("Land", GenerateLandSound);
        GetOrCreateClip("TackleDash", GenerateTackleDashSound);
        GetOrCreateClip("TackleHit", GenerateHitSound);
        GetOrCreateClip("NitroRam", GenerateNitroSound);
        GetOrCreateClip("BellySlamLaunch", GenerateLaunchSound);
        GetOrCreateClip("BellySlamBoom", GenerateSlamExplosionSound);
        GetOrCreateClip("MissileLaunch", GenerateRocketLaunchSound);
        GetOrCreateClip("Explosion", GenerateExplosionSound);
        GetOrCreateClip("ApplePickup", GenerateAppleChimeSound);
        GetOrCreateClip("BumperBounce", GenerateBoingSound);
        GetOrCreateClip("Knockout", GenerateKnockoutSound);
        GetOrCreateClip("Victory", GenerateVictorySound);
        GetOrCreateClip("Defeat", GenerateDefeatSound);
        GetOrCreateClip("ButtonClick", GenerateClickSound);
        GetOrCreateClip("ButtonHover", GenerateHoverSound);
        GetOrCreateClip("TabSwitch", GenerateTabSound);
        GetOrCreateClip("Equip", GenerateEquipSound);
        GetOrCreateClip("BusHorn", GenerateBusHornSound);
        GetOrCreateClip("LassoWhip", GenerateLassoWhipSound);
        GetOrCreateClip("HolidayJingle", GenerateHolidayJingleSound);
        GetOrCreateClip("DivineChoir", GenerateDivineChoirSound);
        GetOrCreateClip("SatelliteLock", GenerateSatelliteLockSound);
        GetOrCreateClip("TsunamiRoar", GenerateTsunamiRoarSound);
        GetOrCreateClip("UltGong", GenerateUltGongSound);
        GetOrCreateClip("DerbyEngine", GenerateDerbyEngineSound);
        GetOrCreateClip("HitMarker", GenerateHitMarkerSound);
        GetOrCreateClip("KillMarker", GenerateKillMarkerSound);
        GetOrCreateClip("ShieldCrack", GenerateShieldCrackSound);
    }

    private AudioClip GetOrCreateClip(string key, System.Func<AudioClip> generator)
    {
        if (!clipCache.TryGetValue(key, out AudioClip clip) || clip == null)
        {
            clip = generator();
            clipCache[key] = clip;
        }
        return clip;
    }

    // ======================== PUBLIC PLAY METHODS ========================

    private static AudioClip s_MinigunLoop, s_MinigunWhir;

    /// <summary>War Pig spin-up: motor whir only (pitch is ramped by the caller). PLACEHOLDER audio.</summary>
    public static AudioClip GetMinigunWhirClip()
    {
        if (s_MinigunWhir != null) return s_MinigunWhir;
        int sampleRate = 44100;
        int samples = sampleRate / 2;
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float saw = ((t * 140f) % 1f) * 2f - 1f;          // 70 whole cycles in 0.5s: loops cleanly
            float hum = Mathf.Sin(t * 2f * Mathf.PI * 280f) * 0.12f;
            data[i] = Mathf.Clamp(saw * 0.22f + hum, -1f, 1f);
        }
        s_MinigunWhir = AudioClip.Create("MinigunWhir", samples, 1, sampleRate, false);
        s_MinigunWhir.SetData(data, 0);
        return s_MinigunWhir;
    }

    /// <summary>War Pig: seamless 0.5s loop of 10 Hz gun bursts over a motor whir (one looping source per War Pig). PLACEHOLDER audio.</summary>
    public static AudioClip GetMinigunLoopClip()
    {
        if (s_MinigunLoop != null) return s_MinigunLoop;
        int sampleRate = 44100;
        int samples = sampleRate / 2;   // 0.5s = exactly 5 rounds -> loops cleanly
        float[] data = new float[samples];
        System.Random rng = new System.Random(67);
        float phase = 0f;
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            phase += 140f / sampleRate;
            float whir = ((phase % 1f) * 2f - 1f) * 0.18f;          // motor
            float local = t % 0.1f;                                    // one round per 0.1s
            float bang = local < 0.03f ? ((float)rng.NextDouble() * 2f - 1f) * (1f - local / 0.03f) * 0.8f : 0f;
            data[i] = Mathf.Clamp(whir + bang, -1f, 1f);
        }
        s_MinigunLoop = AudioClip.Create("MinigunLoop", samples, 1, sampleRate, false);
        s_MinigunLoop.SetData(data, 0);
        return s_MinigunLoop;
    }

    // Optional owner parameters preserve existing source-call compatibility. No RPC payload changes.
    public static void PlayJump(Vector3 pos, PigFighter owner = null) => World("Jump", pos, 0.75f, 1f, 0, owner);
    public static void PlayLand(Vector3 pos, PigFighter owner = null) => World("Land", pos, 0.6f, 1f, 0, owner);
    public static void PlaySlide(Vector3 pos, PigFighter owner = null) => World("TackleDash", pos, 0.7f, 1.1f, 0, owner);
    public static void PlayTackleDash(Vector3 pos, PigFighter owner = null) => World("TackleDash", pos, 0.7f, 1.1f, 1, owner);
    public static void PlayTackleHit(Vector3 pos, PigFighter owner = null) => World("TackleHit", pos, 0.95f, 1f, 1, owner);
    public static void PlayBlockHit(Vector3 pos, PigFighter owner = null) => World("TackleHit", pos, 0.6f, 0.62f, 1, owner);   // duller thud
    public static void PlayParry(Vector3 pos, PigFighter owner = null) { World("UltGong", pos, 0.9f, 1.9f, 1, owner); World("TackleHit", pos, 0.7f, 1.45f, 1, owner); }
    public static void PlayGuardBreak(Vector3 pos, PigFighter owner = null) => World("Knockout", pos, 0.85f, 1.35f, 1, owner);
    public static void PlayShieldBreak(Vector3 pos, PigFighter owner = null) => World("ShieldCrack", pos, 1f, 1f, 1, owner);   // glassy crack + tinkle
    public static void PlayNitroRam(Vector3 pos, PigFighter owner = null) => World("NitroRam", pos, 0.9f, 1f, 2, owner);
    public static void PlayBellySlamLaunch(Vector3 pos, PigFighter owner = null) => World("BellySlamLaunch", pos, 0.8f, 1f, 2, owner);
    public static void PlayBellySlamBoom(Vector3 pos, PigFighter owner = null) => World("BellySlamBoom", pos, 1f, 0.9f, 3, owner);
    public static void PlayMissileLaunch(Vector3 pos, PigFighter owner = null) => World("MissileLaunch", pos, 0.85f, 1f, 2, owner);
    public static void PlayExplosion(Vector3 pos, PigFighter owner = null) => World("Explosion", pos, 1f, 1f, 3, owner);
    public static void PlayApplePickup(Vector3 pos, PigFighter owner = null) => World("ApplePickup", pos, 0.85f, 1f, 1, owner);
    public static void PlayBumperBounce(Vector3 pos, PigFighter owner = null) => World("BumperBounce", pos, 0.9f, 1f, 1, owner);
    public static void PlayKnockout(Vector3 pos, PigFighter owner = null) => World("Knockout", pos, 1f, 0.95f, 3, owner);
    public static void PlayLassoWhip(Vector3 pos, PigFighter owner = null) => World("LassoWhip", pos, 0.95f, 1.05f, 1, owner);
    public static void PlayHolidayJingle(Vector3 pos, PigFighter owner = null) => World("HolidayJingle", pos, 1f, 1f, 2, owner);
    public static void PlayDivineChoir(Vector3 pos, PigFighter owner = null) => World("DivineChoir", pos, 1.05f, 1f, 2, owner);
    public static void PlayChestOpen(Vector3 pos, PigFighter owner = null) => World("Equip", pos, 0.8f, 1f, 1, owner);
    public static void PlayAbilityCue(string key, Vector3 pos, PigFighter owner = null) => World(key, pos, 1f, 1f, 2, owner);

    public static void PlaySatelliteLock(Vector3 pos, float audibleRange, PigFighter owner = null)
        => PlayUltimateCue("SatelliteLock", pos, audibleRange, 1f, owner);

    public static void PlayUltimateCue(string clipKey, Vector3 pos, float audibleRange, float pitch = 1f, PigFighter owner = null)
    {
        if (Instance != null) Instance.Play(clipKey, pos, 1f, pitch, audibleRange, 1.2f, owner, false);
    }

    private static void World(string key, Vector3 pos, float volume, float pitch, int category, PigFighter owner)
    {
        if (Instance == null) return;
        float range = category == 0 ? Instance.movementRange : category == 1 ? Instance.combatRange
            : category == 2 ? Instance.abilityRange : Instance.loudRange;
        Instance.Play(key, pos, volume, pitch, range, category * 0.25f, owner, false);
    }

    public static void PlayButtonClick() => PlayUI("ButtonClick", 0.6f);
    public static void PlayButtonHover() => PlayUI("ButtonHover", 0.35f);
    public static void PlayTabSwitch() => PlayUI("TabSwitch", 0.55f);
    public static void PlayEquip() => PlayUI("Equip", 0.75f);
    public static void PlayVictory() => PlayUI("Victory", 0.9f);
    public static void PlayDefeat() => PlayUI("Defeat", 0.85f);
    public static void PlayBusHorn() => PlayUI("BusHorn", 0.95f);
    public static void PlayHitMarker() => PlayUI("HitMarker", 0.55f);
    public static void PlayKillMarker() => PlayUI("KillMarker", 0.8f);

    public static void SetMasterVolume(float v)
    {
        masterVolume = Mathf.Clamp01(v);
        PlayerPrefs.SetFloat("PigGame_MasterVolume", masterVolume);
        if (Instance != null) Instance.RefreshVolumes();
    }

    public static void SetSfxVolume(float v)
    {
        sfxVolume = Mathf.Clamp01(v);
        PlayerPrefs.SetFloat("PigGame_SfxVolume", sfxVolume);
        if (Instance != null) Instance.RefreshVolumes();
    }

    public static void RegisterListener(AudioListener activeListener)
    {
        if (Instance != null) Instance.listener = activeListener;
    }

    public static void UnregisterListener(AudioListener oldListener)
    {
        if (Instance != null && Instance.listener == oldListener) Instance.listener = null;
    }

    private bool HasListener => listener != null && listener.isActiveAndEnabled;
    private static bool IsLocal(PigFighter owner)
    {
        PigGame game = PigGame.Instance;
        return owner != null && !owner.isAI && !owner.isNetworkRemote && game != null &&
            !game.isSpectating && game.playerFighter == owner;
    }

    private float Score(Voice voice)
    {
        if (voice.ui) return 10f + voice.importance;
        if (IsLocal(voice.owner)) return 10f + voice.importance;
        if (!HasListener) return -1f;
        float distance = Vector3.Distance(listener.transform.position, voice.source.transform.position);
        return voice.importance + voice.gain * Mathf.Clamp01(1f - distance / voice.range);
    }

    private void Release(Voice voice)
    {
        voice.source.Stop();
        voice.source.clip = null;
        voice.owner = null;
        voice.busy = false;
        ActiveVoices--;
    }

    // Recheck listener range and spectator ownership each frame; native 3D attenuation also clamps at zero.
    private void LateUpdate()
    {
        for (int i = 0; i < voices.Length; i++)
        {
            Voice v = voices[i];
            if (v == null || !v.busy) continue;
            bool local = IsLocal(v.owner);
            if (AudioSettings.dspTime >= v.endsAt || (!v.ui && !local && (!HasListener ||
                (listener.transform.position - v.source.transform.position).sqrMagnitude >= v.range * v.range)))
            {
                Release(v);
                continue;
            }
            v.source.spatialBlend = v.ui || local ? 0f : 1f;
        }
    }

    private void RefreshVolumes()
    {
        foreach (Voice v in voices)
            if (v != null && v.busy) v.source.volume = v.gain * masterVolume * sfxVolume;
    }

    private void Play(string key, Vector3 pos, float gain, float pitch, float range, float importance, PigFighter owner, bool ui)
    {
        if (!clipCache.TryGetValue(key, out AudioClip clip) || clip == null) return;
        bool local = IsLocal(owner);
        range = Mathf.Max(0.1f, range);
        if (!ui && !local && (!HasListener || (listener.transform.position - pos).sqrMagnitude >= range * range))
        {
            OutOfRangeSounds++;
            return;
        }
        if (gain * masterVolume * sfxVolume <= 0f) return;
        float score = ui || local ? 10f + importance
            : importance + gain * Mathf.Clamp01(1f - Vector3.Distance(listener.transform.position, pos) / range);
        int chosen = -1;
        float lowest = float.PositiveInfinity;
        for (int i = 0; i < voices.Length; i++)
        {
            Voice v = voices[i];
            if (v.busy && AudioSettings.dspTime >= v.endsAt) Release(v);
            if (!ui && !local && i >= WorldVoiceLimit) continue;
            if (!v.busy) { chosen = i; break; }
            // World effects cannot evict local/UI feedback, even if it occupies a world slot.
            if (!ui && !local && (v.ui || IsLocal(v.owner))) continue;
            float candidate = Score(v);
            if (candidate < lowest) { lowest = candidate; chosen = i; }
        }
        if (chosen < 0 || (voices[chosen].busy && score < lowest)) { DroppedSounds++; return; }
        Voice voice = voices[chosen];
        if (voice.busy) { Release(voice); StolenSounds++; }
        voice.owner = owner;
        voice.ui = ui;
        voice.range = range;
        voice.gain = gain;
        voice.importance = importance;
        voice.source.transform.position = pos;
        voice.source.clip = clip;
        voice.source.volume = gain * masterVolume * sfxVolume;
        voice.source.pitch = Mathf.Clamp(pitch + (ui ? 0f : ((float)audioRandom.NextDouble() * 0.12f - 0.06f)), 0.1f, 3f);
        voice.source.spatialBlend = ui || local ? 0f : 1f;
        voice.source.minDistance = Mathf.Min(3f, range);
        voice.source.maxDistance = range;
        voice.source.priority = ui || local ? 32 : Mathf.Clamp(160 - Mathf.RoundToInt(score * 60f), 64, 220);
        voice.endsAt = AudioSettings.dspTime + clip.length / voice.source.pitch;
        voice.busy = true;
        ActiveVoices++;
        PeakVoices = Mathf.Max(PeakVoices, ActiveVoices);
        PlayedSounds++;
        voice.source.Play();
    }

    private static void PlayUI(string key, float volume)
    {
        if (Instance == null) return;
        float importance = key == "ButtonHover" ? -0.5f : key == "HitMarker" || key == "KillMarker" ? 1.5f
            : key == "Victory" || key == "Defeat" || key == "BusHorn" ? 2f : 0f;
        Instance.Play(key, Vector3.zero, 0.85f * volume, 1f, 1f, importance, null, true);
    }

    [ContextMenu("Log Audio Pool Statistics")]
    private void LogPoolStatistics()
    {
        Debug.Log($"[PigAudio] voices {ActiveVoices}/{VoiceLimit}, peak {PeakVoices}, played {PlayedSounds}, " +
            $"out of range {OutOfRangeSounds}, dropped {DroppedSounds}, stolen {StolenSounds}");
    }

    private void OnDisable()
    {
        foreach (Voice v in voices) if (v != null && v.busy) Release(v);
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        foreach (AudioClip clip in clipCache.Values) if (clip != null) Destroy(clip);
        Instance = null;
    }

    // ======================== SYNTHETIC SOUND GENERATORS ========================

    private AudioClip GenerateHitMarkerSound()
    {
        // Short bright "tick" when the local player lands a hit
        int sampleRate = 44100;
        float duration = 0.06f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float env = Mathf.Exp(-t * 75f) * Mathf.Clamp01(t * 2000f);
            float v = Mathf.Sin(2f * Mathf.PI * 2350f * t) * 0.6f + Mathf.Sin(2f * Mathf.PI * 3900f * t) * 0.25f;
            data[i] = Mathf.Clamp(v * env * 0.7f, -1f, 1f);
        }
        AudioClip clip = AudioClip.Create("HitMarker", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateShieldCrackSound()
    {
        // Glass shield shattering: a sharp noisy crack, then a few bright detuned "tinkles" falling away
        int sampleRate = 44100;
        float duration = 0.55f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        System.Random rng = new System.Random(421);
        float[] tinkleStart = { 0.03f, 0.07f, 0.12f, 0.18f, 0.26f };
        float[] tinkleFreq = { 4200f, 5600f, 3700f, 6300f, 4900f };
        float lp = 0f;
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float noise = (float)rng.NextDouble() * 2f - 1f;
            float hp = noise - lp; lp += (noise - lp) * 0.35f;                      // crude high-pass: bright crackle
            float crack = hp * Mathf.Exp(-t * 38f) * 0.9f;
            float ring = 0f;
            for (int k = 0; k < tinkleStart.Length; k++)
            {
                float lt = t - tinkleStart[k];
                if (lt < 0f) continue;
                float env = Mathf.Exp(-lt * 22f);
                ring += (Mathf.Sin(2f * Mathf.PI * tinkleFreq[k] * lt) + 0.4f * Mathf.Sin(2f * Mathf.PI * tinkleFreq[k] * 1.51f * lt)) * env * 0.22f;
            }
            data[i] = Mathf.Clamp((crack + ring) * Mathf.Clamp01(t * 3000f), -1f, 1f);
        }
        AudioClip clip = AudioClip.Create("ShieldCrack", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateKillMarkerSound()
    {
        // Deeper "thunk" + rising ding when the local player knocks or eliminates a pig
        int sampleRate = 44100;
        float duration = 0.32f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float thunk = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(220f, 90f, Mathf.Clamp01(t / 0.12f)) * t) * Mathf.Exp(-t * 22f);
            float dingT = Mathf.Max(0f, t - 0.035f);
            float ding = Mathf.Sin(2f * Mathf.PI * 1320f * dingT) * Mathf.Exp(-dingT * 11f) * (t > 0.035f ? 1f : 0f);
            data[i] = Mathf.Clamp((thunk * 0.7f + ding * 0.35f) * Mathf.Clamp01(t * 1500f), -1f, 1f);
        }
        AudioClip clip = AudioClip.Create("KillMarker", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateUltGongSound()
    {
        // Deep metallic gong (Boss "Untouchable"). PLACEHOLDER: replace with a voice line like "You can't touch me!"
        int sampleRate = 44100;
        float duration = 1.6f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float env = Mathf.Exp(-t * 2.4f) * Mathf.Clamp01(t * 60f);
            float v = Mathf.Sin(2f * Mathf.PI * 110f * t) * 0.5f
                    + Mathf.Sin(2f * Mathf.PI * 233f * t) * 0.25f
                    + Mathf.Sin(2f * Mathf.PI * 372f * t) * 0.15f * Mathf.Exp(-t * 4f);
            data[i] = Mathf.Clamp(v * env, -1f, 1f);
        }
        AudioClip clip = AudioClip.Create("UltGong", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateDerbyEngineSound()
    {
        // Revving engine sawtooth climbing in pitch (Hotrod "Demolition Derby"). PLACEHOLDER audio.
        int sampleRate = 44100;
        float duration = 1.3f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        float phase = 0f;
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float p = t / duration;
            float freq = Mathf.Lerp(55f, 160f, Mathf.Sqrt(p)) + Mathf.Sin(t * 40f) * 6f;
            phase += freq / sampleRate;
            float saw = (phase % 1f) * 2f - 1f;
            float env = Mathf.Clamp01(t * 10f) * Mathf.Clamp01((1f - p) * 4f);
            data[i] = Mathf.Clamp(saw * env * 0.45f, -1f, 1f);
        }
        AudioClip clip = AudioClip.Create("DerbyEngine", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateTsunamiRoarSound()
    {
        // Rising rumble of filtered noise, swelling into a crash (PLACEHOLDER: replace with a real wave roar / voice line)
        int sampleRate = 44100;
        float duration = 1.4f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        System.Random rng = new System.Random(7);
        float lp = 0f;
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float p = t / duration;
            float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
            float cutoff = Mathf.Lerp(0.02f, 0.25f, Mathf.Clamp01(p * 1.6f));
            lp += (noise - lp) * cutoff;
            float env = Mathf.Clamp01(p * 2.2f) * Mathf.Clamp01((1f - p) * 3f);
            float rumble = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(45f, 90f, p) * t) * 0.35f;
            data[i] = Mathf.Clamp((lp * 1.6f + rumble) * env * 0.7f, -1f, 1f);
        }
        AudioClip clip = AudioClip.Create("TsunamiRoar", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateSatelliteLockSound()
    {
        // Three rising radar beeps followed by a descending "charge-up" sweep
        int sampleRate = 44100;
        float duration = 1.1f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float v = 0f;
            for (int b = 0; b < 3; b++)
            {
                float start = b * 0.16f;
                float bt = t - start;
                if (bt >= 0f && bt < 0.11f)
                {
                    float env = Mathf.Sin((bt / 0.11f) * Mathf.PI);
                    v += Mathf.Sign(Mathf.Sin(2f * Mathf.PI * (880f + b * 220f) * t)) * env * 0.22f;
                }
            }
            if (t > 0.5f)
            {
                float p = (t - 0.5f) / 0.6f;
                float freq = Mathf.Lerp(1600f, 180f, p);
                v += Mathf.Sin(2f * Mathf.PI * freq * t) * (1f - p) * 0.35f;
            }
            data[i] = Mathf.Clamp(v, -1f, 1f);
        }
        AudioClip clip = AudioClip.Create("SatelliteLock", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateHoverSound()
    {
        int sampleRate = 44100;
        float duration = 0.045f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float freq = 1200f + t * 400f;
            float env = 1f - (t / duration);
            data[i] = Mathf.Sin(2f * Mathf.PI * freq * t) * env * 0.3f;
        }
        AudioClip clip = AudioClip.Create("Hover", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateTabSound()
    {
        int sampleRate = 44100;
        float duration = 0.08f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float freq = 750f - t * 3000f;
            float env = Mathf.Sin((t / duration) * Mathf.PI);
            data[i] = Mathf.Sin(2f * Mathf.PI * Mathf.Max(100f, freq) * t) * env * 0.4f;
        }
        AudioClip clip = AudioClip.Create("Tab", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateJumpSound()
    {
        int sampleRate = 44100;
        float duration = 0.18f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float progress = t / duration;
            // Rising chirp from 220Hz to 580Hz with snappy exponential decay
            float freq = Mathf.Lerp(220f, 580f, Mathf.Sqrt(progress));
            float env = Mathf.Pow(1f - progress, 1.4f);
            data[i] = Mathf.Sin(2f * Mathf.PI * freq * t) * env * 0.45f;
        }
        AudioClip clip = AudioClip.Create("Jump", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateLandSound()
    {
        int sampleRate = 44100;
        float duration = 0.12f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float progress = t / duration;
            float tone = Mathf.Sin(2f * Mathf.PI * 90f * t);
            float noise = ((float)audioRandom.NextDouble() * 2f - 1f) * 0.35f;
            float env = Mathf.Pow(1f - progress, 2.5f);
            data[i] = (tone + noise) * env * 0.5f;
        }
        AudioClip clip = AudioClip.Create("Land", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateTackleDashSound()
    {
        int sampleRate = 44100;
        float duration = 0.24f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float progress = t / duration;
            float noise = ((float)audioRandom.NextDouble() * 2f - 1f);
            float env = Mathf.Sin(progress * Mathf.PI); // Smooth swell and fall
            data[i] = noise * env * 0.35f;
        }
        AudioClip clip = AudioClip.Create("TackleDash", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateHitSound()
    {
        int sampleRate = 44100;
        float duration = 0.22f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float progress = t / duration;
            // Meaty low punch (160Hz sliding down to 50Hz) + burst of impact noise
            float freq = Mathf.Lerp(160f, 50f, progress);
            float punch = Mathf.Sin(2f * Mathf.PI * freq * t);
            float noise = ((float)audioRandom.NextDouble() * 2f - 1f) * Mathf.Exp(-progress * 18f);
            float env = Mathf.Exp(-progress * 8.5f);
            data[i] = (punch * 0.7f + noise * 0.5f) * env * 0.65f;
        }
        AudioClip clip = AudioClip.Create("TackleHit", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateNitroSound()
    {
        int sampleRate = 44100;
        float duration = 0.85f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float progress = t / duration;
            // Aggressive engine pitch rising from 110Hz to 380Hz with FM distortion
            float baseFreq = Mathf.Lerp(110f, 380f, Mathf.Pow(progress, 0.7f));
            float mod = Mathf.Sin(2f * Mathf.PI * 55f * t) * 45f;
            float engine = Mathf.Sin(2f * Mathf.PI * (baseFreq + mod) * t);
            float exhaustNoise = ((float)audioRandom.NextDouble() * 2f - 1f) * 0.4f;
            float env = progress < 0.15f ? (progress / 0.15f) : (1f - (progress - 0.15f) / 0.85f);
            data[i] = (engine * 0.65f + exhaustNoise * 0.35f) * env * 0.55f;
        }
        AudioClip clip = AudioClip.Create("NitroRam", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateLaunchSound()
    {
        int sampleRate = 44100;
        float duration = 0.32f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float progress = t / duration;
            float freq = Mathf.Lerp(150f, 620f, progress * progress);
            float tone = Mathf.Sin(2f * Mathf.PI * freq * t);
            float env = Mathf.Sin(progress * Mathf.PI);
            data[i] = tone * env * 0.45f;
        }
        AudioClip clip = AudioClip.Create("BellySlamLaunch", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateSlamExplosionSound()
    {
        int sampleRate = 44100;
        float duration = 0.7f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float progress = t / duration;
            // Massive sub-bass drop (95Hz sliding to 32Hz) + explosive transient
            float subFreq = Mathf.Lerp(95f, 32f, progress);
            float sub = Mathf.Sin(2f * Mathf.PI * subFreq * t);
            float noise = ((float)audioRandom.NextDouble() * 2f - 1f) * Mathf.Exp(-progress * 9f);
            float env = Mathf.Exp(-progress * 4.2f);
            data[i] = (sub * 0.75f + noise * 0.55f) * env * 0.8f;
        }
        AudioClip clip = AudioClip.Create("BellySlamBoom", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateRocketLaunchSound()
    {
        int sampleRate = 44100;
        float duration = 0.38f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float progress = t / duration;
            float hiss = ((float)audioRandom.NextDouble() * 2f - 1f) * (0.6f + Mathf.Sin(t * 80f) * 0.4f);
            float tone = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(300f, 900f, progress) * t) * 0.3f;
            float env = Mathf.Exp(-progress * 3.8f);
            data[i] = (hiss * 0.7f + tone) * env * 0.5f;
        }
        AudioClip clip = AudioClip.Create("MissileLaunch", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateExplosionSound()
    {
        int sampleRate = 44100;
        float duration = 0.65f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float progress = t / duration;
            float noise = ((float)audioRandom.NextDouble() * 2f - 1f);
            float boom = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(120f, 38f, progress) * t);
            float env = Mathf.Exp(-progress * 5.5f);
            data[i] = (noise * 0.65f + boom * 0.6f) * env * 0.75f;
        }
        AudioClip clip = AudioClip.Create("Explosion", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateAppleChimeSound()
    {
        int sampleRate = 44100;
        float duration = 0.38f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        // 3-note arpeggio (C5: 523Hz, E5: 659Hz, G5: 784Hz)
        float[] notes = new float[] { 523.25f, 659.25f, 783.99f };
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            int noteIndex = Mathf.Clamp((int)(t / (duration / 3f)), 0, 2);
            float noteT = t - noteIndex * (duration / 3f);
            float freq = notes[noteIndex];
            float tone = Mathf.Sin(2f * Mathf.PI * freq * noteT);
            float env = Mathf.Exp(-noteT * 12f);
            data[i] = tone * env * 0.5f;
        }
        AudioClip clip = AudioClip.Create("ApplePickup", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateBoingSound()
    {
        int sampleRate = 44100;
        float duration = 0.3f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float progress = t / duration;
            // Oscillating frequency wobble (pinball bumper boing)
            float freq = 320f + Mathf.Sin(2f * Mathf.PI * 18f * t) * 110f;
            float tone = Mathf.Sin(2f * Mathf.PI * freq * t);
            float env = Mathf.Exp(-progress * 6.5f);
            data[i] = tone * env * 0.6f;
        }
        AudioClip clip = AudioClip.Create("BumperBounce", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateKnockoutSound()
    {
        int sampleRate = 44100;
        float duration = 0.9f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float progress = t / duration;
            float freq = Mathf.Lerp(440f, 65f, progress);
            float tone = Mathf.Sin(2f * Mathf.PI * freq * t);
            float noise = ((float)audioRandom.NextDouble() * 2f - 1f) * 0.3f;
            float env = Mathf.Exp(-progress * 3.2f);
            data[i] = (tone + noise) * env * 0.7f;
        }
        AudioClip clip = AudioClip.Create("Knockout", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateVictorySound()
    {
        int sampleRate = 44100;
        float duration = 1.1f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        // Victorious fanfare arpeggio: C4, E4, G4, C5
        float[] notes = new float[] { 261.63f, 329.63f, 392.00f, 523.25f };
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            int idx = Mathf.Clamp((int)(t / (duration / 4f)), 0, 3);
            float noteT = t - idx * (duration / 4f);
            float tone = Mathf.Sin(2f * Mathf.PI * notes[idx] * noteT);
            float harmonic = Mathf.Sin(2f * Mathf.PI * notes[idx] * 2f * noteT) * 0.3f;
            float env = Mathf.Exp(-noteT * 4.5f);
            data[i] = (tone + harmonic) * env * 0.5f;
        }
        AudioClip clip = AudioClip.Create("Victory", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateDefeatSound()
    {
        int sampleRate = 44100;
        float duration = 0.95f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        // Descending sad minor notes: G4 -> F4 -> Eb4 -> D4
        float[] notes = new float[] { 392f, 349.23f, 311.13f, 293.66f };
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            int idx = Mathf.Clamp((int)(t / (duration / 4f)), 0, 3);
            float noteT = t - idx * (duration / 4f);
            float tone = Mathf.Sin(2f * Mathf.PI * notes[idx] * noteT);
            float env = Mathf.Exp(-noteT * 3.5f);
            data[i] = tone * env * 0.45f;
        }
        AudioClip clip = AudioClip.Create("Defeat", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateClickSound()
    {
        int sampleRate = 44100;
        float duration = 0.045f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float progress = t / duration;
            data[i] = Mathf.Sin(2f * Mathf.PI * 880f * t) * (1f - progress) * 0.35f;
        }
        AudioClip clip = AudioClip.Create("ButtonClick", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateEquipSound()
    {
        int sampleRate = 44100;
        float duration = 0.14f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float progress = t / duration;
            float freq = Mathf.Lerp(400f, 800f, progress);
            data[i] = Mathf.Sin(2f * Mathf.PI * freq * t) * (1f - progress) * 0.4f;
        }
        AudioClip clip = AudioClip.Create("Equip", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateBusHornSound()
    {
        int sampleRate = 44100;
        float duration = 0.75f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float progress = t / duration;
            // Dual-tone harmonic bus horn (190Hz + 240Hz + slight brass vibrato)
            float vibrato = Mathf.Sin(2f * Mathf.PI * 5.5f * t) * 3.5f;
            float wave1 = Mathf.Sin(2f * Mathf.PI * (190f + vibrato) * t);
            float wave2 = Mathf.Sin(2f * Mathf.PI * (238f + vibrato) * t);
            float envelope = Mathf.Sin(progress * Mathf.PI); // smooth swell & decay
            data[i] = (wave1 * 0.45f + wave2 * 0.35f) * envelope * 0.75f;
        }
        AudioClip clip = AudioClip.Create("BusHorn", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateLassoWhipSound()
    {
        int sampleRate = 44100;
        float duration = 0.36f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float progress = t / duration;
            // High whistle sweep rising then snapping into sharp crack
            float sweepFreq = Mathf.Lerp(450f, 1800f, Mathf.Pow(progress, 0.6f));
            float whoosh = Mathf.Sin(2f * Mathf.PI * sweepFreq * t) * (1f - progress);
            float crack = ((float)audioRandom.NextDouble() * 2f - 1f) * Mathf.Exp(-Mathf.Abs(progress - 0.7f) * 28f);
            data[i] = (whoosh * 0.4f + crack * 0.65f) * 0.85f;
        }
        AudioClip clip = AudioClip.Create("LassoWhip", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateHolidayJingleSound()
    {
        int sampleRate = 44100;
        float duration = 0.65f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        // 3 harmonic bells (C6: 1046.5Hz, E6: 1318.5Hz, G6: 1568Hz)
        float[] freqs = new float[] { 1046.5f, 1318.5f, 1568.0f };
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float sum = 0f;
            for (int b = 0; b < freqs.Length; b++)
            {
                float decay = Mathf.Exp(-t * (4.5f + b * 1.2f));
                float shimmer = 1f + 0.15f * Mathf.Sin(2f * Mathf.PI * 18f * t);
                sum += Mathf.Sin(2f * Mathf.PI * freqs[b] * t) * decay * shimmer * 0.3f;
            }
            data[i] = sum;
        }
        AudioClip clip = AudioClip.Create("HolidayJingle", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip GenerateDivineChoirSound()
    {
        int sampleRate = 44100;
        float duration = 1.1f;
        int samples = (int)(sampleRate * duration);
        float[] data = new float[samples];
        // Celestial organ / choir triad (A4: 440Hz, C#5: 554.37Hz, E5: 659.25Hz, A5: 880Hz)
        float[] chord = new float[] { 440.0f, 554.37f, 659.25f, 880.0f };
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float progress = t / duration;
            float env = Mathf.Sin(progress * Mathf.PI); // swell up and fade
            float vibrato = Mathf.Sin(2f * Mathf.PI * 4.8f * t) * 4.2f;
            float sum = 0f;
            for (int c = 0; c < chord.Length; c++)
            {
                float wave = Mathf.Sin(2f * Mathf.PI * (chord[c] + vibrato) * t);
                sum += wave * (0.24f / chord.Length);
            }
            data[i] = sum * env * 1.1f;
        }
        AudioClip clip = AudioClip.Create("DivineChoir", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
