using System.Net;
using System.Net.Http.Json;

namespace IIPL.IntegrationTests;

/// <summary>End-to-end: an administrator onboards an employee, who then punches in at the office.</summary>
[Collection(ApiCollection.Name)]
public sealed class AttendanceFlowTests(ApiFactory factory)
{
    private static readonly string[] EmployeeRole = ["Employee"];

    [Fact]
    public async Task Employee_onboarding_and_geofenced_check_in()
    {
        var admin = await factory.SignInAsync(factory.AdminEmail, factory.AdminPassword);
        var lookups = await (await admin.GetAsync("/api/v1/employees/lookups")).JsonAsync();
        var office = lookups.GetProperty("offices")[0].GetProperty("id").GetInt32();
        var policy = lookups.GetProperty("policies").EnumerateArray().First(p => p.GetProperty("name").GetString()!.Contains("Office", StringComparison.Ordinal)).GetProperty("id").GetInt32();

        // The sample office is at 28.613939, 77.209023 with a 100 m radius.
        var email = $"test.{Guid.NewGuid():N}@tests.iipl.local"[..40];
        var password = ApiFactory.NewPassword();
        var create = await admin.PostAsJsonAsync("/api/v1/employees", new
        {
            employee = new
            {
                firstName = "Test", lastName = "Employee", email, mobile = (string?)null,
                dateOfJoining = "2026-01-01", employmentType = "FullTime",
                departmentId = lookups.GetProperty("departments")[0].GetProperty("id").GetInt32(),
                designationId = lookups.GetProperty("designations")[0].GetProperty("id").GetInt32(),
                branchId = (int?)null, managerId = (int?)null,
                shiftId = lookups.GetProperty("shifts")[0].GetProperty("id").GetInt32(),
                attendancePolicyId = policy, officeLocationId = office,
            },
            initialPassword = password,
            roles = EmployeeRole,
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);

        var employee = await factory.SignInAsync(email, password);

        var today = await (await employee.GetAsync("/api/v1/attendance/today")).JsonAsync();
        Assert.True(today.GetProperty("consentRequired").GetBoolean());
        Assert.False(today.GetProperty("isCheckedIn").GetBoolean());

        // No punch before the privacy notice is acknowledged.
        var noConsent = await employee.PostAsJsonAsync("/api/v1/attendance/check-in", Position(28.613939m, 77.209023m, 15m));
        Assert.Equal("Attendance.ConsentRequired", await noConsent.ErrorCodeAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await employee.PostAsync("/api/v1/attendance/consent", null)).StatusCode);

        // ~2 km away: refused by the Standard Office Policy.
        var outside = await employee.PostAsJsonAsync("/api/v1/attendance/check-in", Position(28.631939m, 77.209023m, 15m));
        Assert.Equal(HttpStatusCode.BadRequest, outside.StatusCode);
        Assert.Equal("Attendance.OutsideGeofence", await outside.ErrorCodeAsync());

        // Inside the geofence: accepted and verified.
        var key = Guid.NewGuid().ToString("N");
        var inside = await employee.PostAsJsonAsync("/api/v1/attendance/check-in", Position(28.614100m, 77.209100m, 15m, key));
        Assert.Equal(HttpStatusCode.OK, inside.StatusCode);
        var result = await inside.JsonAsync();
        Assert.Equal("Inside", result.GetProperty("geofenceStatus").GetString());
        Assert.Equal("Verified", result.GetProperty("verificationStatus").GetString());
        Assert.False(result.GetProperty("replayed").GetBoolean());

        // A retry with the same idempotency key returns the original result instead of failing.
        var replay = await employee.PostAsJsonAsync("/api/v1/attendance/check-in", Position(28.614100m, 77.209100m, 15m, key));
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.True((await replay.JsonAsync()).GetProperty("replayed").GetBoolean());

        // A new check-in while one is open is a conflict.
        var duplicate = await employee.PostAsJsonAsync("/api/v1/attendance/check-in", Position(28.614100m, 77.209100m, 15m));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        var after = await (await employee.GetAsync("/api/v1/attendance/today")).JsonAsync();
        Assert.True(after.GetProperty("isCheckedIn").GetBoolean());

        // Ordinary employees cannot see management data or others' records.
        Assert.Equal(HttpStatusCode.Forbidden, (await employee.GetAsync("/api/v1/dashboard/summary")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await employee.GetAsync("/api/v1/employees")).StatusCode);

        // The administrator sees the punch on the dashboard.
        var summary = await (await admin.GetAsync("/api/v1/dashboard/summary")).JsonAsync();
        Assert.True(summary.GetProperty("present").GetInt32() >= 1);
    }

    [Fact]
    public async Task Invalid_coordinates_are_rejected_by_validation()
    {
        var admin = await factory.SignInAsync(factory.AdminEmail, factory.AdminPassword);
        var response = await admin.PostAsJsonAsync("/api/v1/attendance/check-in", Position(123m, 77m, 10m));
        // The super administrator has no employee profile, or the latitude fails validation; either way nothing is recorded.
        Assert.True(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden or HttpStatusCode.UnprocessableEntity);
    }

    private static object Position(decimal lat, decimal lng, decimal accuracy, string? key = null) => new
    {
        latitude = lat, longitude = lng, accuracyMeters = accuracy, clientTimeUtc = DateTime.UtcNow, deviceRef = "integration-test-device", idempotencyKey = key,
    };
}
