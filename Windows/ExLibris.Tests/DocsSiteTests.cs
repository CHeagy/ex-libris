using System.Text.RegularExpressions;

namespace ExLibris.Tests;

public class DocsSiteTests
{
    private static string DocsFolder()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, "site", "exlibris", "docs"))) folder = folder.Parent;
        Assert.NotNull(folder);
        return Path.Combine(folder.FullName, "site", "exlibris", "docs");
    }

    [Fact]
    public void Every_link_between_the_documentation_pages_leads_somewhere()
    {
        var docs = DocsFolder();
        var pages = Directory.GetFiles(docs, "*.html");
        Assert.True(pages.Length >= 7, $"only {pages.Length} pages");
        foreach (var page in pages)
        {
            var html = File.ReadAllText(page);
            foreach (Match m in Regex.Matches(html, @"(?:href|src)=""([^""]+)"""))
            {
                var link = m.Groups[1].Value;
                if (link.StartsWith("http", StringComparison.Ordinal) || link.StartsWith("ms-settings:", StringComparison.Ordinal)) continue;
                var parts = link.Split('#', 2);
                var target = parts[0].Length == 0 ? page : Path.GetFullPath(Path.Combine(docs, parts[0]));
                if (parts[0].EndsWith('/') || parts[0] is "." or "./" or "..") target = Path.Combine(target, "index.html");
                Assert.True(File.Exists(target), $"{Path.GetFileName(page)}: {link}");
                if (parts.Length == 2)
                    Assert.True(File.ReadAllText(target).Contains($"id=\"{parts[1]}\""), $"{Path.GetFileName(page)}: {link} has no such section");
            }
        }
    }

    [Fact]
    public void The_documentation_index_lists_every_page()
    {
        var docs = DocsFolder();
        var index = File.ReadAllText(Path.Combine(docs, "index.html"));
        foreach (var page in Directory.GetFiles(docs, "*.html").Select(Path.GetFileName).Where(n => n != "index.html"))
            Assert.Contains($"href=\"{page}\"", index);
    }
}