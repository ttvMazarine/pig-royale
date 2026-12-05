using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

public static class PigCareer
{
    public const int CurrentSeasonNumber = 3;
    public const string CurrentSeasonName = "SKYBOUND";
    private const string BackupPref = "PigRoyale_CareerHistoryV1";
    private static PigCareerStore store;
    public static PigCareerStore Store { get { Initialize(); return store; } }
    public static PigCareerStats Totals => Store.Totals;

    public static string SavePath
    {
        get
        {
#if UNITY_EDITOR
            string testDirectory = Environment.GetEnvironmentVariable("PIG_ROYALE_CAREER_TEST_DIRECTORY");
            if (!string.IsNullOrEmpty(testDirectory)) return Path.Combine(testDirectory, "career-v1.json");
#endif
            string directory;
#if UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Personal), "Library", "Application Support");
#else
            directory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
#endif
            return Path.Combine(directory, "PigRoyale", "career-v1.json");
        }
    }

    public static void Initialize()
    {
        if (store != null) return;
        var imports = new List<PigCareerImport> { new PigCareerImport {
            id = Application.companyName + "/" + Application.productName,
            stats = ReadStats(key => PlayerPrefs.GetInt(key, 0)) } };
#if UNITY_EDITOR
        bool isolated = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PIG_ROYALE_CAREER_TEST_DIRECTORY"));
#else
        bool isolated = false;
#endif
        if (!isolated)
            foreach (string product in new[] { "pih", "PigBR" })
                if (!string.Equals(product, Application.productName, StringComparison.OrdinalIgnoreCase))
                    imports.Add(new PigCareerImport { id = Application.companyName + "/" + product, stats = ReadLegacyProfile(product) });
        store = new PigCareerStore(SavePath, CurrentSeasonNumber, CurrentSeasonName, imports, PlayerPrefs.GetString(BackupPref, ""));
        PersistPrefsMirror();
    }

    public static void RecordKill() { Store.RecordKill(); PersistPrefsMirror(); }
    public static void RecordMatch(bool won) { Store.RecordMatch(won); PersistPrefsMirror(); }

    private static void PersistPrefsMirror()
    {
        var stats = store.Totals;
        PlayerPrefs.SetInt(MainMenu.PREF_CAREER_WINS, stats.wins);
        PlayerPrefs.SetInt(MainMenu.PREF_CAREER_KILLS, stats.kills);
        PlayerPrefs.SetInt(MainMenu.PREF_CAREER_MATCHES, stats.matches);
        PlayerPrefs.SetInt(MainMenu.PREF_CAREER_XP, stats.xp);
        PlayerPrefs.SetInt(MainMenu.PREF_CAREER_COINS, stats.coins);
        PlayerPrefs.SetString(BackupPref, store.ToJson());
        PlayerPrefs.Save();
    }

    private static PigCareerStats ReadStats(Func<string, int> get) => new PigCareerStats {
        wins = Math.Max(0, get(MainMenu.PREF_CAREER_WINS)), kills = Math.Max(0, get(MainMenu.PREF_CAREER_KILLS)),
        matches = Math.Max(0, get(MainMenu.PREF_CAREER_MATCHES)), xp = Math.Max(0, get(MainMenu.PREF_CAREER_XP)),
        coins = Math.Max(0, get(MainMenu.PREF_CAREER_COINS)) };

    private static PigCareerStats ReadLegacyProfile(string product)
    {
#if UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
        return ReadStats(key => ReadMacInt("unity." + Application.companyName + "." + product, key));
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        var best = new PigCareerStats();
        foreach (string prefix in new[] { @"Software\", @"Software\Unity\UnityEditor\" })
        {
            using (var registry = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(prefix + Application.companyName + @"\" + product))
            {
                if (registry == null) continue;
                var stats = ReadStats(key => {
                    foreach (string name in registry.GetValueNames())
                        if (name == key || name.StartsWith(key + "_h")) return Convert.ToInt32(registry.GetValue(name, 0));
                    return 0;
                });
                if (stats.xp > best.xp || stats.matches > best.matches) best = stats;
            }
        }
        return best;
#else
        return new PigCareerStats();
#endif
    }

#if UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    [DllImport(CoreFoundation)] private static extern IntPtr CFStringCreateWithCString(IntPtr allocator, string text, uint encoding);
    [DllImport(CoreFoundation)] private static extern IntPtr CFPreferencesCopyAppValue(IntPtr key, IntPtr applicationID);
    [DllImport(CoreFoundation)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool CFNumberGetValue(IntPtr number, int type, out int value);
    [DllImport(CoreFoundation)] private static extern ulong CFGetTypeID(IntPtr value);
    [DllImport(CoreFoundation)] private static extern ulong CFNumberGetTypeID();
    [DllImport(CoreFoundation)] private static extern void CFRelease(IntPtr value);
    private static int ReadMacInt(string domain, string key)
    {
        IntPtr application = IntPtr.Zero, name = IntPtr.Zero, number = IntPtr.Zero;
        try
        {
            application = CFStringCreateWithCString(IntPtr.Zero, domain, 0x08000100);
            name = CFStringCreateWithCString(IntPtr.Zero, key, 0x08000100);
            number = CFPreferencesCopyAppValue(name, application);
            return number != IntPtr.Zero && CFGetTypeID(number) == CFNumberGetTypeID() && CFNumberGetValue(number, 3, out int value) ? value : 0;
        }
        catch (Exception error) { Debug.LogWarning("[PigCareer] Legacy profile read failed: " + error.Message); return 0; }
        finally
        {
            if (number != IntPtr.Zero) CFRelease(number);
            if (name != IntPtr.Zero) CFRelease(name);
            if (application != IntPtr.Zero) CFRelease(application);
        }
    }
#endif
}
