using System.Text.RegularExpressions;
using AMBackup.Tests.Support;

namespace AMBackup.Tests;

/// <summary>A style or brush named twice in one file stops the app opening, so it's caught here, on any PC.</summary>
public class XamlKeyTests
{
    [Fact]
    public void No_XAML_file_names_the_same_resource_twice()
    {
        foreach (var file in RepoFiles.Find(Path.Combine("src", "AMBackup"), "*.xaml"))
        {
            var keys = Regex.Matches(File.ReadAllText(file), "x:Key=\"([^\"]+)\"").Select(m => m.Groups[1].Value);
            var twice = keys.GroupBy(k => k).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Assert.True(twice.Count == 0, $"{RepoFiles.Relative(file)} names {string.Join(", ", twice)} more than once.");
        }
    }
}
