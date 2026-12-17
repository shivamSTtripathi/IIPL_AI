using System.Net;
using System.Net.Http.Json;
using IIPL.Domain.Attendance;
using IIPL.Domain.Common;
using IIPL.Domain.Field;
using IIPL.Domain.Scheduling;
using IIPL.Infrastructure.Persistence;
using IIPL.Shared.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace IIPL.IntegrationTests;

/// <summary>Field visit 150 m punch rule, midnight reset of a missed punch-out, and several punches in one day.</summary>
[Collection(ApiCollection.Name)]
public sealed class AttendanceRulesTests(ApiFactory factory)
{
    private static readonly string[] FieldRole = ["Field Employee"];

    // The sample office is at 28.613939, 77.209023 with a 100 m radius.
    private const decimal OfficeLat = 28.613939m;
    private const decimal OfficeLng = 77.209023m;

    // A client site far from the office.
    private const decimal SiteLat = 28.700000m;
    private const decimal SiteLng = 77.100000m;

    [Fact]
    public async Task Several_punches_in_a_day_are_allowed_and_all_in_out_time_is_added_up()
    {
        var (client, employeeId) = await CreateEmployeeAsync();

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/attendance/check-in", Position(OfficeLat, OfficeLng))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/attendance/check-out", Position(OfficeLat, OfficeLng))).StatusCode);
        }

        var today = await (await client.GetAsync("/api/v1/attendance/today")).JsonAsync();
        Assert.False(today.GetProperty("isCheckedIn").GetBoolean());
        Assert.Equal(6, today.GetProperty("events").GetArrayLength());

        // The reported total equals the sum of the three in-to-out sessions as stored.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var events = await db.AttendanceEvents.AsNoTracking().Where(e => e.EmployeeId == employeeId).OrderBy(e => e.OccurredAtUtc).ToListAsync();
        var expected = TimeSpan.Zero;
        for (var i = 0; i < events.Count; i += 2)
        {
            expected += events[i + 1].OccurredAtUtc - events[i].OccurredAtUtc;
        }

        Assert.Equal((int)Math.Floor(expected.TotalMinutes), today.GetProperty("totalInOutMinutes").GetInt32());
    }

    [Fact]
    public async Task Session_left_open_from_yesterday_is_reset_at_midnight()
    {
        var (client, employeeId) = await CreateEmployeeAsync();
        var yesterday = IndiaTime.DateOf(DateTime.UtcNow).AddDays(-1);

        // Yesterday: punched in at 10:00 IST and never punched out.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var shift = await db.Employees.Where(e => e.Id == employeeId).Join(db.Shifts, e => e.ShiftId, s => s.Id, (_, s) => s).FirstAsync();
            var inAt = IndiaTime.ToUtc(yesterday, new TimeOnly(10, 0));
            db.AttendanceEvents.Add(AttendanceEvent.Create(employeeId, yesterday, AttendanceEventType.CheckIn, AttendanceMethod.OfficeGps, inAt, inAt,
                new GeoPoint(OfficeLat, OfficeLng), 10m, GeofenceAssessment.NotApplicable, null, new DeviceContext(null, null, null), null, "test"));
            var record = new AttendanceRecord(employeeId, yesterday);
            record.Apply(AttendanceCalculator.Calculate(ShiftRule.From(shift), yesterday,
                [new AttendanceEventSnapshot(AttendanceEventType.CheckIn, AttendanceMethod.OfficeGps, inAt, RiskFlags.None)], shift.IsWeeklyOff(yesterday), dayClosed: false));
            db.AttendanceRecords.Add(record);
            await db.SaveChangesAsync();
        }

        // Today starts clean: not checked in, and a new punch-in is accepted.
        var today = await (await client.GetAsync("/api/v1/attendance/today")).JsonAsync();
        Assert.False(today.GetProperty("isCheckedIn").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/attendance/check-in", Position(OfficeLat, OfficeLng))).StatusCode);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var closed = await db.AttendanceRecords.AsNoTracking().FirstAsync(r => r.EmployeeId == employeeId && r.AttendanceDate == yesterday);
            Assert.True(closed.IsClosed);
            Assert.Equal(AttendanceStatus.Incomplete, closed.Status);
            Assert.Equal(0, closed.WorkedMinutes);
        }
    }

    [Fact]
    public async Task Field_visit_punches_are_allowed_only_within_150_m_of_the_visit_location()
    {
        var (client, employeeId) = await CreateEmployeeAsync();
        int assignmentId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var assignment = new FieldAssignment(employeeId, employeeId, "Client site", null, new GeoPoint(SiteLat, SiteLng), FieldAssignment.DefaultRadiusMeters,
                "Audit", IndiaTime.DateOf(DateTime.UtcNow), null, null);
            db.FieldAssignments.Add(assignment);
            await db.SaveChangesAsync();
            assignmentId = assignment.Id;
        }

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/api/v1/field-assignments/{assignmentId}/accept", null)).StatusCode);

        // About 330 m away: refused. No location: refused.
        var far = await client.PostAsJsonAsync($"/api/v1/field-assignments/{assignmentId}/check-in", Position(SiteLat + 0.003m, SiteLng));
        Assert.Equal(HttpStatusCode.BadRequest, far.StatusCode);
        Assert.Equal("Field.OutsideVisitLocation", await far.ErrorCodeAsync());
        var noLocation = await client.PostAsJsonAsync($"/api/v1/field-assignments/{assignmentId}/check-in", new { latitude = (decimal?)null, longitude = (decimal?)null });
        Assert.Equal("Field.LocationRequired", await noLocation.ErrorCodeAsync());

        // About 111 m away: allowed.
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/v1/field-assignments/{assignmentId}/check-in", Position(SiteLat + 0.001m, SiteLng))).StatusCode);

        // While the visit is in progress, the day's punch-out also needs the visit location.
        var outAway = await client.PostAsJsonAsync("/api/v1/attendance/check-out", Position(OfficeLat, OfficeLng));
        Assert.Equal("Field.OutsideVisitLocation", await outAway.ErrorCodeAsync());

        // Visit check-out follows the same rule.
        var visitOutFar = await client.PostAsJsonAsync($"/api/v1/field-assignments/{assignmentId}/check-out", Position(SiteLat + 0.003m, SiteLng));
        Assert.Equal("Field.OutsideVisitLocation", await visitOutFar.ErrorCodeAsync());
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/v1/field-assignments/{assignmentId}/check-out", Position(SiteLat, SiteLng))).StatusCode);

        // After the visit is finished, punching out for the day works from anywhere, as before.
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/attendance/check-out", Position(OfficeLat, OfficeLng))).StatusCode);
    }

    private async Task<(HttpClient Client, int EmployeeId)> CreateEmployeeAsync()
    {
        var admin = await factory.SignInAsync(factory.AdminEmail, factory.AdminPassword);
        var lookups = await (await admin.GetAsync("/api/v1/employees/lookups")).JsonAsync();

        // A field policy without the one-minute wait between punch-in and punch-out, so the test can punch quickly.
        int policyId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var policy = new AttendancePolicy($"Test {Guid.NewGuid():N}"[..30], allowOfficeGps: true, allowField: true, allowRemote: false,
                OutsideGeofenceAction.Reject, allowCheckInOnOffDays: true, minMinutesBetweenCheckInAndOut: 0);
            db.AttendancePolicies.Add(policy);
            await db.SaveChangesAsync();
            policyId = policy.Id;
        }

        var email = $"rules.{Guid.NewGuid():N}@tests.iipl.local"[..40];
        var password = ApiFactory.NewPassword();
        var create = await admin.PostAsJsonAsync("/api/v1/employees", new
        {
            employee = new
            {
                firstName = "Rules", lastName = "Tester", email, mobile = (string?)null,
                dateOfJoining = "2026-01-01", employmentType = "FullTime",
                departmentId = lookups.GetProperty("departments")[0].GetProperty("id").GetInt32(),
                designationId = lookups.GetProperty("designations")[0].GetProperty("id").GetInt32(),
                branchId = (int?)null, managerId = (int?)null,
                shiftId = lookups.GetProperty("shifts")[0].GetProperty("id").GetInt32(),
                attendancePolicyId = policyId,
                officeLocationId = lookups.GetProperty("offices")[0].GetProperty("id").GetInt32(),
            },
            initialPassword = password,
            roles = FieldRole,
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var employeeId = (await create.JsonAsync()).GetProperty("id").GetInt32();

        var client = await factory.SignInAsync(email, password);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/v1/attendance/consent", null)).StatusCode);
        return (client, employeeId);
    }

    private static object Position(decimal lat, decimal lng) => new
    {
        latitude = lat, longitude = lng, accuracyMeters = 10m, clientTimeUtc = DateTime.UtcNow, deviceRef = "integration-test-device",
        idempotencyKey = Guid.NewGuid().ToString("N"),
    };
}
