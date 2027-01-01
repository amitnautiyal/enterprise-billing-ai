using BillingAI.Domain;

namespace BillingAI.UnitTests;

public class BillingReferencesTests
{
    [Theory]
    [InlineData("Was I charged twice for inv-1001?", "INV-1001")]
    [InlineData("INV-1001, then inv-1001 again", "INV-1001")]
    [InlineData("Credit CN-77 against INV-1002", "CN-77,INV-1002")]
    [InlineData("Where is invoice 1001?", "INV-1001")]
    [InlineData("Invoice #1002 and INV-1001", "INV-1002,INV-1001")]
    [InlineData("invoice number 1003", "INV-1003")]
    [InlineData("invoice no. 1004", "INV-1004")]
    [InlineData("I have an invoice for 1500 rupees", "")]
    [InlineData("invoice 500", "")]                       // not four digits
    [InlineData("invoice 1500.00 is wrong", "")]          // an amount
    [InlineData("Order XINV-1001", "")]          // must start at a word boundary
    public void Extract_ReturnsNormalisedReferences(string text, string expected) =>
        Assert.Equal(expected, string.Join(",", BillingReferences.Extract(text)));
}