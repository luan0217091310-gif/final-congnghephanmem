using SaigonBite.Core.Security;

namespace SaigonBite.Tests;

public class TouristIdentityRulesTests
{
    [Theory]
    [InlineData("a1234Z", true)]
    [InlineData("A1234567z", true)]
    [InlineData("A1234", false)]
    [InlineData("A123456789", false)]
    [InlineData("A1234１", false)]
    [InlineData("A12345\n", false)]
    public void PassportAcceptsSixToNineAsciiLettersOrDigits(string passport, bool valid)
    {
        Assert.Equal(valid, AccountRules.IsPassport(passport));
    }
}
