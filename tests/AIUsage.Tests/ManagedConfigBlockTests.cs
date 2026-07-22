namespace AIUsage.Tests;

public class ManagedConfigBlockTests
{
    [Fact]
    public void ReplaceIsIdempotentAndPreservesUserContent()
    {
        const string original = "model = \"gpt-5\"\n# user comment\n";

        var first = ManagedConfigBlock.Replace(original, "aiusage", "port = 4318");
        var second = ManagedConfigBlock.Replace(first, "aiusage", "port = 4318");

        Assert.Contains("model = \"gpt-5\"", second);
        Assert.Contains("# user comment", second);
        Assert.Equal(first, second);
    }

    [Fact]
    public void ReplaceUpdatesExistingManagedBlock()
    {
        const string original = "model = \"gpt-5\"\n# BEGIN AIUsage aiusage\nport = 1111\n# END AIUsage aiusage\n";

        var replaced = ManagedConfigBlock.Replace(original, "aiusage", "port = 4318");

        Assert.Contains("model = \"gpt-5\"", replaced);
        Assert.Contains("port = 4318", replaced);
        Assert.DoesNotContain("port = 1111", replaced);
        Assert.Equal(1, replaced.Split("# BEGIN AIUsage aiusage", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public async Task ApplyWithBackupCreatesBackupBeforeManagedWrite()
    {
        using var temp = new TemporaryDirectory();
        var configPath = Path.Combine(temp.Path, "config.toml");
        var backupPath = Path.Combine(temp.Path, "config.toml.aiusage.bak");
        const string original = "model = \"gpt-5\"\n";

        await File.WriteAllTextAsync(configPath, original);

        await ManagedConfigBlock.ApplyWithBackupAsync(
            configPath,
            backupPath,
            "codex",
            "base_url = \"http://127.0.0.1:4318\"");

        Assert.Equal(original, await File.ReadAllTextAsync(backupPath));
        Assert.Contains("# BEGIN AIUsage codex", await File.ReadAllTextAsync(configPath));
        Assert.Contains("base_url = \"http://127.0.0.1:4318\"", await File.ReadAllTextAsync(configPath));
    }

    [Fact]
    public async Task RestoreFromBackupRestoresOriginalAndRemovesBackup()
    {
        using var temp = new TemporaryDirectory();
        var configPath = Path.Combine(temp.Path, "config.toml");
        var backupPath = Path.Combine(temp.Path, "config.toml.aiusage.bak");
        const string original = "model = \"gpt-5\"\n";

        await File.WriteAllTextAsync(configPath, "# BEGIN AIUsage codex\nmanaged = true\n# END AIUsage codex\n");
        await File.WriteAllTextAsync(backupPath, original);

        var restored = await ManagedConfigBlock.RestoreFromBackupAsync(configPath, backupPath);

        Assert.True(restored);
        Assert.Equal(original, await File.ReadAllTextAsync(configPath));
        Assert.False(File.Exists(backupPath));
    }
}
