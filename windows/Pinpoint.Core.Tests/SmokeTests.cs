using Pinpoint.Core;
using Xunit;

namespace Pinpoint.Core.Tests;

public class SmokeTests
{
    [Fact]
    public void ProductNameIsPinpoint()
    {
        Assert.Equal("Pinpoint", CoreInfo.ProductName);
    }
}
