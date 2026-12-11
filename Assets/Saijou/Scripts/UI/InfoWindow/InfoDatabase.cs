using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>1ページ分の表示内容</summary>
[Serializable]
public class InfoPage
{
    public int page;
    public string title;
    public string body;
    public string imageName; // Resources/InfoImages/ 内のスプライト名（空なら画像なし）
}

/// <summary>1つの情報（複数ページ）</summary>
[Serializable]
public class InfoEntry
{
    public string id;        // 情報ID
    public string trigger;   // 表示タイミング名（例: GameStart, NodeFirst_Add）
    public bool once;        // trueなら1回見たら二度と自動表示しない
    public List<InfoPage> pages = new List<InfoPage>();
}

/// <summary>CSV → InfoEntry 変換</summary>
public static class InfoDatabase
{
    public static Dictionary<string, InfoEntry> Load(TextAsset csv)
    {
        var result = new Dictionary<string, InfoEntry>();
        if (csv == null) { Debug.LogError("[Info] CSVが設定されていません"); return result; }

        var rows = ParseCsv(csv.text);
        if (rows.Count < 2) return result;

        // ヘッダーから列位置を取得（列順が変わっても動く）
        var header = rows[0];
        int Col(string name)
        {
            for (int i = 0; i < header.Count; i++)
                if (header[i].Trim().ToLower() == name) return i;
            return -1;
        }
        int cId = Col("id"), cTrig = Col("trigger"), cOnce = Col("once"),
            cPage = Col("page"), cTitle = Col("title"), cBody = Col("body"), cImg = Col("image");

        if (cId < 0) { Debug.LogError("[Info] CSVに id 列がありません"); return result; }

        string Get(List<string> r, int c) => (c >= 0 && c < r.Count) ? r[c].Trim() : "";

        for (int i = 1; i < rows.Count; i++)
        {
            var r = rows[i];
            string id = Get(r, cId);
            if (string.IsNullOrEmpty(id)) continue;

            if (!result.TryGetValue(id, out var entry))
            {
                entry = new InfoEntry { id = id };
                result[id] = entry;
            }

            // trigger / once は最初に書いてあった行を採用（空欄の行は無視）
            string trig = Get(r, cTrig);
            if (!string.IsNullOrEmpty(trig)) entry.trigger = trig;
            string once = Get(r, cOnce).ToLower();
            if (once == "1" || once == "true") entry.once = true;

            int.TryParse(Get(r, cPage), out int pageNo);
            entry.pages.Add(new InfoPage
            {
                page = pageNo,
                title = Get(r, cTitle),
                // CSV内の "\n"（文字としてのバックスラッシュn）を改行に変換
                body = Get(r, cBody).Replace("\\n", "\n"),
                imageName = Get(r, cImg),
            });
        }

        foreach (var e in result.Values)
            e.pages.Sort((a, b) => a.page.CompareTo(b.page));

        return result;
    }

    /// <summary>ダブルクォート・セル内改行・カンマ対応のCSVパーサ</summary>
    static List<List<string>> ParseCsv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool inQuote = false;

        if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1); // BOM除去

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (inQuote)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else inQuote = false;
                }
                else cell.Append(c);
            }
            else
            {
                if (c == '"') inQuote = true;
                else if (c == ',') { row.Add(cell.ToString()); cell.Length = 0; }
                else if (c == '\r') { /* 無視 */ }
                else if (c == '\n')
                {
                    row.Add(cell.ToString()); cell.Length = 0;
                    if (row.Count > 1 || row[0] != "") rows.Add(row);
                    row = new List<string>();
                }
                else cell.Append(c);
            }
        }
        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            rows.Add(row);
        }
        return rows;
    }
}