// Turns a script file into parts (split on "# " headings) made of blocks.
using System;
using System.Collections.Generic;

enum Kind { Text, Cue, Code, Image, Title }

class Block
{
    public Kind Kind;
    public string Text;
    public Block(Kind kind, string text) { Kind = kind; Text = text; }
}

class Part
{
    public string Title = "";
    public readonly List<Block> Blocks = new List<Block>();
}

static class Script
{
    // Code is anything between ``` fences, or a line indented by 4 spaces or a tab.
    public static List<Part> Parse(string text)
    {
        List<Part> parts = new List<Part>();
        Part part = new Part();
        bool fence = false;
        foreach (string raw in text.Replace("\r", "").Replace("\t", "    ").Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith("```")) { fence = !fence; continue; }
            if (fence) { part.Blocks.Add(new Block(Kind.Code, raw.TrimEnd())); continue; }
            if (line.Length > 0 && raw.StartsWith("    "))
            {
                part.Blocks.Add(new Block(Kind.Code, raw.Substring(4).TrimEnd()));
                continue;
            }
            if (line.StartsWith("# "))
            {
                Add(parts, part);
                part = new Part();
                part.Title = line.Substring(2).Trim();
                part.Blocks.Add(new Block(Kind.Title, part.Title));
            }
            else if (line.StartsWith("[img:", StringComparison.OrdinalIgnoreCase) && line.EndsWith("]"))
                part.Blocks.Add(new Block(Kind.Image, line.Substring(5, line.Length - 6).Trim()));
            else if (line.StartsWith("[") && line.EndsWith("]"))
                part.Blocks.Add(new Block(Kind.Cue, line));
            else
                part.Blocks.Add(new Block(Kind.Text, line));
        }
        Add(parts, part);
        if (parts.Count == 0) parts.Add(new Part());
        return parts;
    }

    static void Add(List<Part> parts, Part part)
    {
        foreach (Block b in part.Blocks)
            if (b.Kind != Kind.Text || b.Text.Length > 0) { parts.Add(part); return; }
    }
}
