using BillingAI.Domain;

namespace BillingAI.UnitTests;

public class BillingReferencesTests
{
    [Theory]
    [InlineData("Was I charged twice for inv-1001?", "INV-1001")]
    [InlineData("INV-1001, then inv-1001 again", "INV-1001")]
    [InlineData("Credit CN-77 against INV-1002", "CN-77,INV-1002")]
    [InlineData("Where is invoice 1001?", "")]   // known limit: no prefix, no reference
    [InlineData("Order XINV-1001", "")]          // must start at a word boundary
    public void Extract_ReturnsNormalisedReferences(string text, string expected) =>
        Assert.Equal(expected, string.Join(",", BillingReferences.Extract(text)));
}