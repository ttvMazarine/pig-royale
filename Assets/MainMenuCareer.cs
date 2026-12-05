using UnityEngine;

public partial class MainMenu
{
    private Vector2 careerScroll;

    private void DrawCareerScreen()
    {
        var store = PigCareer.Store;
        var totals = store.Totals;
        var panel = new Rect(35f, 75f, PigUI.Width - 70f, PigUI.Height - 120f);
        GUI.Box(panel, GUIContent.none, cardStyle);
        float x = panel.x + 22f, y = panel.y + 16f, w = panel.width - 44f;
        DrawFortniteShadowLabel(new Rect(x, y, w, 34f), "CAREER", labelTitleStyle, new Color(.25f, .95f, 1f), 2f);
        DrawFittedLabel(new Rect(x, y + 37f, w, 22f), $"{GetProfileName().ToUpperInvariant()}  •  LIFETIME TOTALS ACROSS ALL SEASONS", labelSubtitleStyle, 9);
        y += 72f;
        float gap = 12f, cellW = (w - gap * 2f) / 3f;
        string[] labels = { "CAREER LEVEL", "VICTORY ROYALES", "KILLS", "MATCHES PLAYED", "TOTAL XP", "COINS" };
        string[] values = { totals.Level.ToString("N0"), totals.wins.ToString("N0"), totals.kills.ToString("N0"),
            totals.matches.ToString("N0"), totals.xp.ToString("N0"), totals.coins.ToString("N0") };
        for (int i = 0; i < labels.Length; i++)
        {
            var cell = new Rect(x + (i % 3) * (cellW + gap), y + (i / 3) * 86f, cellW, 76f);
            GUI.Box(cell, GUIContent.none, cardInnerStyle);
            DrawFittedLabel(new Rect(cell.x + 14f, cell.y + 8f, cell.width - 28f, 19f), labels[i], headerBadgeStyle, 9);
            DrawFortniteShadowLabel(new Rect(cell.x + 14f, cell.y + 29f, cell.width - 28f, 35f), values[i], labelTitleStyle,
                i == 0 ? new Color(1f, .88f, .15f) : Color.white, 1.5f);
        }
        y += 176f;
        int xpInLevel = totals.xp % XpPerLevel;
        DrawFittedLabel(new Rect(x, y, w, 20f), $"LEVEL {totals.Level}  •  {xpInLevel:N0} / {XpPerLevel:N0} XP TO LEVEL {totals.Level + 1}  •  CAREER LEVEL CARRIES ACROSS SEASONS", headerBadgeStyle, 8);
        GUI.Box(new Rect(x, y + 25f, w, 7f), GUIContent.none, statBarBgStyle);
        if (xpInLevel > 0) GUI.Box(new Rect(x, y + 25f, w * xpInLevel / XpPerLevel, 7f), GUIContent.none, statBarFillStyle);
        y += 48f;
        DrawFittedLabel(new Rect(x, y, w, 26f), "SEASON HISTORY", labelBoldStyle, 10);
        y += 30f;

        float tableW = w - 18f;
        float[] widths = { .30f, .08f, .08f, .10f, .13f, .10f, .11f, .10f };
        string[] headers = { "SEASON", "WINS", "KILLS", "MATCHES", "XP EARNED", "COINS", "CAREER LVL", "WIN RATE" };
        float cx = x;
        for (int i = 0; i < headers.Length; i++)
        {
            DrawFittedLabel(new Rect(cx + 8f, y, tableW * widths[i] - 12f, 22f), headers[i], headerBadgeStyle, 8);
            cx += tableW * widths[i];
        }
        y += 28f;
        float availableH = Mathf.Max(48f, panel.yMax - y - 64f);
        PigUI.TouchScroll(new Rect(x, y, w, availableH), ref careerScroll);
        careerScroll = GUI.BeginScrollView(new Rect(x, y, w, availableH), careerScroll,
            new Rect(0, 0, tableW, Mathf.Max(availableH - 1, store.Data.seasons.Count * 58f)));
        int index = 0;
        for (int n = store.Data.seasons.Count - 1; n >= 0; n--)
        {
            var season = store.Data.seasons[n];
            float rowY = index++ * 58f;
            GUI.Box(new Rect(0, rowY, tableW, 52f), GUIContent.none, cardInnerStyle);
            bool current = season.number == PigCareer.CurrentSeasonNumber;
            string name = season.number < 0 ? season.name : $"SEASON {season.number}: {season.name}";
            string[] fields = { name, season.wins.ToString("N0"), season.kills.ToString("N0"), season.matches.ToString("N0"),
                season.xp.ToString("N0"), season.coins.ToString("N0"), store.CareerLevelAtEnd(season).ToString("N0"),
                season.matches > 0 ? (100f * season.wins / season.matches).ToString("0.0") + "%" : "—" };
            float colX = 0;
            for (int i = 0; i < fields.Length; i++)
            {
                DrawFittedLabel(new Rect(colX + 8f, rowY + 6f, tableW * widths[i] - 12f, 22f), fields[i], labelBoldStyle, 8);
                if (i == 0)
                    DrawFittedLabel(new Rect(colX + 8f, rowY + 29f, tableW * widths[i] - 12f, 17f),
                        current ? "CURRENT SEASON" : (season.number < 0 ? "RECOVERED LIFETIME RECORDS" : "ARCHIVED"), headerBadgeStyle, 8);
                colX += tableW * widths[i];
            }
        }
        GUI.EndScrollView();
        DrawFittedLabel(new Rect(x, panel.yMax - 54f, w, 40f),
            "Earlier builds saved lifetime totals only, so older seasons appear in one combined archive. Separate season records begin with Season 3; your career level never resets.",
            labelSubtitleStyle, 8, true);
    }
}
