using Salon.Core.Scheduling;
using Salon.Core.Tests.Support;

namespace Salon.Core.Tests.Scheduling;

/// <summary><c>backoff.json</c>: <c>RetryBackoff.delay(afterFailures:)</c> in seconds.</summary>
public class BackoffVectorTests
{
    public static TheoryData<string> Cases => Vectors.Names("backoff");

    [Theory, MemberData(nameof(Cases))]
    public void Vector(string name)
    {
        var c = Vectors.Case("backoff", name);
        var delay = RetryBackoff.Delay(c.Input.GetProperty("failures").GetInt32());
        Vectors.Near(c.Expected.GetDouble(), delay.TotalSeconds, c.Tolerance, name);
    }
}
