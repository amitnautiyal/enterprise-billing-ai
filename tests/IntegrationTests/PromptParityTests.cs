using BillingAI.Api.Classification;

public class PromptParityTests
{
    [Fact]
    public void DotNetPrompt_EqualsCanonicalFile()
    {
        // Walk up from the build folder until the contracts folder is found
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "contracts")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);

        // ReadAllText keeps any CR characters, so a CRLF file fails here
        var expected = File.ReadAllText(Path.Combine(dir.FullName, "contracts", "prompts", "inquiry-prompt.txt"));
        Assert.Equal(expected, InquiryPromptText.Value);

        // Hash the file's raw bytes independently, so a wrong encoding or length in our code shows up
        var bytes = File.ReadAllBytes(Path.Combine(dir.FullName, "contracts", "prompts", "inquiry-prompt.txt"));
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes))[..12],
                    InquiryPromptText.Hash);
    }
}
