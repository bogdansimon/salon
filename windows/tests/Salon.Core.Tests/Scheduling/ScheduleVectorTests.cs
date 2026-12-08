using System.Text.Json;
using Salon.Core.Scheduling;
using Salon.Core.Storage;
using Salon.Core.Support;
using Salon.Core.Tests.Support;

namespace Salon.Core.Tests.Scheduling;

/// <summary><c>schedule.json</c>: dueDate, isChangeDue and nextTime in an explicit IANA time zone.</summary>
public class ScheduleVectorTests
{
    public static TheoryData<string> Cases => Vectors.Names("schedule");

    [Theory, MemberData(nameof(Cases))]
    public void Vector(string name)
    {
        var c = Vectors.Case("schedule", name);
        var input = c.Input;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(input.GetProperty("timeZone").GetString()!);
        var frequency = ChangeFrequencyExtensions.FromRawValue(input.GetProperty("frequency").GetString())
            ?? throw new InvalidOperationException("bad frequency");
        var time = input.GetProperty("time");
        var schedule = new ChangeSchedule(frequency, new TimeOfDay(time.GetProperty("hour").GetInt32(), time.GetProperty("minute").GetInt32()), zone);

        DateTimeOffset? Date(string key) =>
            input.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? SalonJson.ParseDate(v.GetString()!) : null;

        switch (input.GetProperty("fn").GetString())
        {
            case "dueDate":
                var due = schedule.DueDate(Date("lastChange"), Date("notBefore"));
                if (c.Expected.ValueKind == JsonValueKind.Null) Assert.Null(due);
                else if (c.Expected.GetString() == "distantPast") Assert.Equal(DateTimeOffset.MinValue, due);
                else Assert.Equal(SalonJson.ParseDate(c.Expected.GetString()!), due);
                break;
            case "isChangeDue":
                Assert.Equal(c.Expected.GetBoolean(), schedule.IsChangeDue(Date("lastChange"), Date("now")!.Value, Date("notBefore")));
                break;
            case "nextTime":
                Assert.Equal(SalonJson.ParseDate(c.Expected.GetString()!), schedule.NextTime(Date("now")!.Value));
                break;
            default:
                throw new InvalidOperationException($"unknown fn in {name}");
        }
    }
}
