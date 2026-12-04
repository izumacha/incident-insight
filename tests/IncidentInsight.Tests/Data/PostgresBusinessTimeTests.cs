using IncidentInsight.Web.Data;
using IncidentInsight.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace IncidentInsight.Tests.Data;

public class PostgresBusinessTimeTests
{
    [Fact]
    public void ModelStoresFormAndOptionalBusinessTimesAsLocalTimestamps()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql("Host=localhost;Database=model_test")
            .Options;
        using var db = new ApplicationDbContext(options);

        var occurredAt = db.Model.FindEntityType(typeof(Incident))!
            .FindProperty(nameof(Incident.OccurredAt))!;
        var completedAt = db.Model.FindEntityType(typeof(PreventiveMeasure))!
            .FindProperty(nameof(PreventiveMeasure.CompletedAt))!;
        Assert.Equal("timestamp without time zone", occurredAt.GetColumnType());
        Assert.Equal("timestamp without time zone", completedAt.GetColumnType());
    }
}
