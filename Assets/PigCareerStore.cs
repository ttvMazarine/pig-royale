using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

[Serializable]
public class PigCareerStats
{
    public int wins, kills, matches, xp, coins;
    public int Level => 1 + xp / MainMenu.XpPerLevel;
    public bool HasProgress => wins > 0 || kills > 0 || matches > 0 || xp > 0 || coins > 0;
    public void Add(PigCareerStats other)
    {
        wins += other.wins; kills += other.kills; matches += other.matches;
        xp += other.xp; coins += other.coins;
    }
}

[Serializable]
public class PigCareerSeason : PigCareerStats
{
    public int number;
    public string name;
}

[Serializable]
public class PigCareerData
{
    public int version = 1;
    public long revision;
    public List<PigCareerSeason> seasons = new List<PigCareerSeason>();
    public List<string> importedProfiles = new List<string>();
}

public class PigCareerImport
{
    public string id;
    public PigCareerStats stats;
}

/// <summary>Season history in a stable save file, with a previous-good backup and one-time imports.</summary>
public sealed class PigCareerStore
{
    public PigCareerData Data { get; private set; }
    public string SavePath { get; }
    private readonly int seasonNumber;
    private readonly string seasonName;

    public PigCareerStore(string path, int currentSeason, string name, IEnumerable<PigCareerImport> imports, string fallbackJson = null)
    {
        SavePath = path; seasonNumber = currentSeason; seasonName = name;
        Data = Read(path);
        var backup = Read(path + ".bak");
        var fallback = Parse(fallbackJson);
        if (backup != null && (Data == null || backup.revision > Data.revision)) Data = backup;
        if (fallback != null && (Data == null || fallback.revision > Data.revision)) Data = fallback;
        if (Data == null) Data = new PigCareerData();
        foreach (var import in imports)
        {
            if (import == null || import.stats == null || Data.importedProfiles.Exists(id => string.Equals(id, import.id, StringComparison.OrdinalIgnoreCase))) continue;
            if (import.stats.HasProgress)
            {
                var archive = Data.seasons.Find(s => s.number == -1);
                if (archive == null)
                {
                    archive = new PigCareerSeason { number = -1, name = "EARLIER SEASONS (COMBINED)" };
                    Data.seasons.Add(archive);
                }
                archive.Add(import.stats);
            }
            // Checkpoint empty profiles too, or their first earned rewards would be re-imported on restart.
            Data.importedProfiles.Add(import.id);
        }
        CurrentSeason();
        Data.seasons.Sort((a, b) => a.number.CompareTo(b.number));
        Save();
    }

    public PigCareerStats Totals
    {
        get { var result = new PigCareerStats(); foreach (var season in Data.seasons) result.Add(season); return result; }
    }

    public int CareerLevelAtEnd(PigCareerSeason season)
    {
        int xp = 0;
        foreach (var row in Data.seasons) if (row.number <= season.number) xp += row.xp;
        return 1 + xp / MainMenu.XpPerLevel;
    }

    private PigCareerSeason CurrentSeason()
    {
        var season = Data.seasons.Find(s => s.number == seasonNumber);
        if (season == null)
        {
            season = new PigCareerSeason { number = seasonNumber, name = seasonName };
            Data.seasons.Add(season);
        }
        return season;
    }

    public void RecordKill()
    {
        var season = CurrentSeason();
        season.kills++; season.xp += MainMenu.KillXP; season.coins += MainMenu.KillCoins;
        Save();
    }

    public void RecordMatch(bool won)
    {
        var season = CurrentSeason();
        season.matches++;
        if (won) season.wins++;
        season.xp += won ? MainMenu.WinXP : MainMenu.MatchXP;
        season.coins += won ? MainMenu.WinCoins : MainMenu.MatchCoins;
        Save();
    }

    public string ToJson() => JsonUtility.ToJson(Data, true);

    public bool Save()
    {
        Data.revision++;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SavePath));
            string temp = SavePath + ".tmp";
            File.WriteAllText(temp, ToJson());
            if (File.Exists(SavePath))
            {
                // Do not replace a good recovery backup with an unreadable primary file.
                if (Read(SavePath) != null) File.Replace(temp, SavePath, SavePath + ".bak");
                else { File.Delete(SavePath); File.Move(temp, SavePath); }
            }
            else { File.Move(temp, SavePath); File.Copy(SavePath, SavePath + ".bak", true); }
            return true;
        }
        catch (Exception error)
        {
            Debug.LogWarning("[PigCareer] Could not write career backup: " + error.Message);
            return false;
        }
    }

    private static PigCareerData Read(string path)
    {
        try { return File.Exists(path) ? Parse(File.ReadAllText(path)) : null; }
        catch (Exception) { return null; }
    }

    private static PigCareerData Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var data = JsonUtility.FromJson<PigCareerData>(json);
            if (data == null || data.version != 1 || data.seasons == null || data.importedProfiles == null) return null;
            var numbers = new HashSet<int>();
            foreach (var season in data.seasons)
                if (season == null || !numbers.Add(season.number) || season.wins < 0 || season.kills < 0 ||
                    season.matches < 0 || season.xp < 0 || season.coins < 0) return null;
            return data;
        }
        catch (Exception) { return null; }
    }
}
