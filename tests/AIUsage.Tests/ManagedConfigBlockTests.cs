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
}
