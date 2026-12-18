using System.Net;
using System.Text.RegularExpressions;

namespace IIPL.Web.Tests;

public sealed partial class WebSmokeTests
{
    [Fact]
    public async Task Employee_edit_updates_username_and_shows_back_button()
    {
        var admin = await factory.SignInAsync(factory.AdminEmail, factory.AdminPassword);
        var detailsHtml = await admin.GetStringAsync("/Employees/Details/6");
        Assert.Contains("rohan.das@sample.iipl.local", detailsHtml, StringComparison.Ordinal);

        var editHtml = await admin.GetStringAsync("/Employees/Edit/6");
        Assert.Contains("Back", editHtml, StringComparison.Ordinal);
        Assert.Contains("name=\"UserName\"", editHtml, StringComparison.Ordinal);

        var token = Regex.Match(editHtml, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var rowVersion = Regex.Match(editHtml, "name=\"RowVersion\" value=\"([^\"]+)\"").Groups[1].Value;
        var email = Regex.Match(editHtml, "id=\"Email\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        var firstName = Regex.Match(editHtml, "id=\"FirstName\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        var lastName = Regex.Match(editHtml, "id=\"LastName\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        var doj = Regex.Match(editHtml, "id=\"DateOfJoining\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        var deptId = Regex.Match(editHtml, "id=\"DepartmentId\"[^>]*>.*?<option selected=\"selected\" value=\"(\\d+)\"", RegexOptions.Singleline).Groups[1].Value;
        var desigId = Regex.Match(editHtml, "id=\"DesignationId\"[^>]*>.*?<option selected=\"selected\" value=\"(\\d+)\"", RegexOptions.Singleline).Groups[1].Value;
        var shiftId = Regex.Match(editHtml, "id=\"ShiftId\"[^>]*>.*?<option selected=\"selected\" value=\"(\\d+)\"", RegexOptions.Singleline).Groups[1].Value;
        var policyId = Regex.Match(editHtml, "id=\"AttendancePolicyId\"[^>]*>.*?<option selected=\"selected\" value=\"(\\d+)\"", RegexOptions.Singleline).Groups[1].Value;

        using var updateReq = new HttpRequestMessage(HttpMethod.Post, "/Employees/Edit/6")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["RowVersion"] = rowVersion,
                ["FirstName"] = firstName,
                ["LastName"] = lastName,
                ["Email"] = email,
                ["UserName"] = "rohan.updated",
                ["DateOfJoining"] = doj,
                ["EmploymentType"] = "FullTime",
                ["DepartmentId"] = deptId,
                ["DesignationId"] = desigId,
                ["ShiftId"] = shiftId,
                ["AttendancePolicyId"] = policyId,
            }),
        };
        var postRes = await admin.SendAsync(updateReq);
        Assert.Equal(HttpStatusCode.Redirect, postRes.StatusCode);

        var updatedDetails = await admin.GetStringAsync("/Employees/Details/6");
        Assert.Contains("rohan.updated", updatedDetails, StringComparison.Ordinal);

        // Restore original username so subsequent tests using rohan.das@sample.iipl.local remain unaffected
        var editAgain = await admin.GetStringAsync("/Employees/Edit/6");
        var rv2 = Regex.Match(editAgain, "name=\"RowVersion\" value=\"([^\"]+)\"").Groups[1].Value;
        using var restoreReq = new HttpRequestMessage(HttpMethod.Post, "/Employees/Edit/6")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["RowVersion"] = rv2,
                ["FirstName"] = firstName,
                ["LastName"] = lastName,
                ["Email"] = email,
                ["UserName"] = email,
                ["DateOfJoining"] = doj,
                ["EmploymentType"] = "FullTime",
                ["DepartmentId"] = deptId,
                ["DesignationId"] = desigId,
                ["ShiftId"] = shiftId,
                ["AttendancePolicyId"] = policyId,
            }),
        };
        Assert.Equal(HttpStatusCode.Redirect, (await admin.SendAsync(restoreReq)).StatusCode);
    }

    [Fact]
    public async Task Organization_branch_edit_toggle_active_and_delete_work()
    {
        var admin = await factory.SignInAsync(factory.AdminEmail, factory.AdminPassword);
        var html = await admin.GetStringAsync("/Organization?tab=branches");
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;

        // Add branch
        var createRes = await admin.PostAsync("/Organization/SaveBranch", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Code"] = "BR-TMP",
            ["Name"] = "Temp Branch",
            ["Address"] = "Floor 2",
        }));
        Assert.Equal(HttpStatusCode.Redirect, createRes.StatusCode);

        var afterAdd = await admin.GetStringAsync("/Organization?tab=branches");
        Assert.Contains("BR-TMP", afterAdd, StringComparison.Ordinal);
        var idMatch = Regex.Match(afterAdd, @"<input type=""hidden"" name=""Id"" value=""(\d+)"" />\s*<div[^>]*><input[^>]*name=""Code"" value=""BR-TMP""", RegexOptions.Singleline);
        Assert.True(idMatch.Success);
        var branchId = idMatch.Groups[1].Value;

        // Edit branch
        var editRes = await admin.PostAsync("/Organization/SaveBranch", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Id"] = branchId,
            ["Code"] = "BR-TMP2",
            ["Name"] = "Temp Branch Renamed",
            ["Address"] = "Floor 3",
        }));
        Assert.Equal(HttpStatusCode.Redirect, editRes.StatusCode);
        var afterEdit = await admin.GetStringAsync("/Organization?tab=branches");
        Assert.Contains("BR-TMP2", afterEdit, StringComparison.Ordinal);
        Assert.Contains("Temp Branch Renamed", afterEdit, StringComparison.Ordinal);

        // Deactivate then re-activate branch
        var deactRes = await admin.PostAsync("/Organization/SetActive", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["kind"] = "branch",
            ["id"] = branchId,
            ["isActive"] = "false",
        }));
        Assert.Equal(HttpStatusCode.Redirect, deactRes.StatusCode);
        Assert.Contains("Inactive", await admin.GetStringAsync("/Organization?tab=branches"), StringComparison.Ordinal);

        var actRes = await admin.PostAsync("/Organization/SetActive", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["kind"] = "branch",
            ["id"] = branchId,
            ["isActive"] = "true",
        }));
        Assert.Equal(HttpStatusCode.Redirect, actRes.StatusCode);

        // Delete unused branch
        var delRes = await admin.PostAsync("/Organization/DeleteBranch", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["id"] = branchId,
        }));
        Assert.Equal(HttpStatusCode.Redirect, delRes.StatusCode);
        var afterDel = await admin.GetStringAsync("/Organization?tab=branches");
        Assert.DoesNotContain("BR-TMP2", afterDel, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Super_admin_and_hr_see_employee_attendance_below_my_attendance_and_open_employee_records()
    {
        var admin = await factory.SignInAsync(factory.AdminEmail, factory.AdminPassword);
        var adminPage = await admin.GetStringAsync("/Dashboard/Management");
        Assert.Contains("Employee attendance", adminPage, StringComparison.Ordinal);
        Assert.Contains("href=\"/Attendance\"", adminPage, StringComparison.Ordinal);

        var adminAttList = await admin.GetStringAsync("/Attendance");
        Assert.Contains("View attendance", adminAttList, StringComparison.Ordinal);
        Assert.Contains("/Attendance/Employee/", adminAttList, StringComparison.Ordinal);

        var empRecordPage = await admin.GetStringAsync("/Attendance/Employee/6");
        Assert.Contains("Back to employee attendance", empRecordPage, StringComparison.Ordinal);

        var hr = await factory.SignInAsync("priya.sharma@sample.iipl.local", factory.SamplePassword);
        var hrPage = await hr.GetStringAsync("/Dashboard/Me");
        var myIdx = hrPage.IndexOf("My attendance", StringComparison.Ordinal);
        var empIdx = hrPage.IndexOf("Employee attendance", StringComparison.Ordinal);
        var histIdx = hrPage.IndexOf("My history", StringComparison.Ordinal);
        Assert.True(myIdx > 0 && empIdx > myIdx && histIdx > empIdx);
        Assert.Equal(HttpStatusCode.OK, (await hr.GetAsync("/Attendance")).StatusCode);

        var employee = await factory.SignInAsync("sanjay.bhatt@sample.iipl.local", factory.SamplePassword);
        var empPage = await employee.GetStringAsync("/Dashboard/Me");
        Assert.DoesNotContain("Employee attendance", empPage, StringComparison.Ordinal);
        var deniedAttList = await employee.GetAsync("/Attendance");
        Assert.Equal(HttpStatusCode.Redirect, deniedAttList.StatusCode);
        Assert.Contains("AccessDenied", deniedAttList.Headers.Location!.ToString(), StringComparison.Ordinal);
    }
}
