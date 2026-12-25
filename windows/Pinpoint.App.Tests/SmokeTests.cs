using Pinpoint.Core;
using Xunit;

namespace Pinpoint.App.Tests;

public class SmokeTests
{
    [Fact]
    public void AppReferencesCore()
    {
        Assert.Equal("Pinpoint", CoreInfo.ProductName);
    }
}
