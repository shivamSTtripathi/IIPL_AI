# Database design — IIPLAttendanceMonitoring

_Generated from the implemented schema (migration `InitialCreate`, 14-12-2026). SQL Server, collation of the server default._

## Conventions

- Schemas: `identity` (ASP.NET Core Identity, permissions, refresh tokens), `org`, `sched`, `att`, `field`, `audit`.
- All timestamps are UTC `datetime2(3)` with a `Utc` suffix; the India date of a punch is stored separately as `AttendanceDate` (`date`).
- Coordinates `decimal(9,6)`, distances and accuracy in metres `decimal(10,2)`. Enums are stored as readable strings; `RiskFlags` is an integer bit field.
- Master data is soft-deleted (`IsDeleted`, filtered by a global query filter; unique indexes are filtered on `IsDeleted = 0`). Attendance events are never deleted or updated.
- `RowVersion` (rowversion) gives optimistic concurrency on editable rows. `CreatedAtUtc/By`, `UpdatedAtUtc/By` are filled by an EF Core interceptor.
- Integrity rules enforced in the database: one attendance record per employee per date; at most one open session per employee (filtered unique index `UX_AttendanceRecords_OneOpenSession`); at most one open field visit per employee (`UX_FieldVisits_OneOpenVisit`); idempotency key unique per employee; check constraints on radius, accuracy and coordinates.

## Entity relationship diagram

```mermaid
erDiagram
  Branches ||--o{ Departments : has
  Departments ||--o{ Employees : employs
  Designations ||--o{ Employees : titles
  Employees ||--o{ Employees : "reports to"
  Shifts ||--o{ Employees : works
  AttendancePolicies ||--o{ Employees : "governed by"
  OfficeLocations ||--o{ Employees : "based at"
  Branches ||--o{ OfficeLocations : has
  Employees ||--o{ AttendanceEvents : punches
  Employees ||--o{ AttendanceRecords : "daily record"
  OfficeLocations ||--o{ AttendanceEvents : "checked against"
  Employees ||--o{ FieldAssignments : "assigned to"
  FieldAssignments ||--o| FieldVisits : "visited as"
  Employees ||--o{ LocationConsents : acknowledges
  Users ||--o| Employees : "signs in as"
  Users ||--o{ UserRoles : has
  Roles ||--o{ UserRoles : grants
  Roles ||--o{ RolePermissions : has
  Permissions ||--o{ RolePermissions : "granted by"
  Users ||--o{ RefreshTokens : holds
```

## Data dictionary

Identity tables (`identity.Users`, `Roles`, `UserRoles`, `UserClaims`, `RoleClaims`, `UserLogins`, `UserTokens`) follow ASP.NET Core Identity with integer keys. `Users` adds `DisplayName`, `IsActive`, `MustChangePassword`, `CreatedAtUtc`, `LastLoginUtc`; `Roles` adds `Description`, `IsSystem`. `identity.Permissions` and `identity.RolePermissions` hold the permission matrix; `identity.RefreshTokens` stores only SHA-256 hashes of refresh tokens with family, expiry, revocation and replacement links.

### att.AttendanceEvents

Append-only punch log (never edited). Each row keeps position, accuracy, geofence result, verification and risk flags.

| Column | Type | Null | Keys |
|---|---|---|---|
| Id | bigint | not null | PK |
| EmployeeId | int | not null | FK>Employees |
| AttendanceDate | date | not null |  |
| EventType | nvarchar(20) | not null |  |
| Method | nvarchar(20) | not null |  |
| OccurredAtUtc | datetime2 | not null |  |
| ClientTimeUtc | datetime2 | null |  |
| Latitude | decimal(9,6) | null |  |
| Longitude | decimal(9,6) | null |  |
| AccuracyMeters | decimal(10,2) | null |  |
| DistanceMeters | decimal(10,2) | null |  |
| GeofenceStatus | nvarchar(20) | not null |  |
| OfficeLocationId | int | null | FK>OfficeLocations |
| FieldVisitId | bigint | null | FK>FieldVisits |
| VerificationStatus | nvarchar(20) | not null |  |
| RiskFlags | int | not null |  |
| DeviceRefHash | nchar | null |  |
| IpAddress | nvarchar(64) | null |  |
| UserAgent | nvarchar(512) | null |  |
| IdempotencyKey | nvarchar(64) | null |  |
| Notes | nvarchar(500) | null |  |
| CreatedAtUtc | datetime2 | not null |  |
| CreatedBy | nvarchar(256) | null |  |

### att.AttendanceRecords

One row per employee per India date, recalculated from events by the attendance calculator.

| Column | Type | Null | Keys |
|---|---|---|---|
| Id | bigint | not null | PK |
| EmployeeId | int | not null | FK>Employees |
| AttendanceDate | date | not null |  |
| FirstCheckInUtc | datetime2 | null |  |
| LastCheckOutUtc | datetime2 | null |  |
| OpenSessionStartUtc | datetime2 | null |  |
| WorkedMinutes | int | not null |  |
| BreakMinutes | int | not null |  |
| LateMinutes | int | not null |  |
| EarlyLeaveMinutes | int | not null |  |
| OvertimeMinutes | int | not null |  |
| Status | nvarchar(30) | not null |  |
| PrimaryMethod | nvarchar(20) | null |  |
| HasRiskFlags | bit | not null |  |
| IsClosed | bit | not null |  |
| LastEventUtc | datetime2 | null |  |
| CreatedAtUtc | datetime2 | not null |  |
| CreatedBy | nvarchar(256) | null |  |
| UpdatedAtUtc | datetime2 | null |  |
| UpdatedBy | nvarchar(256) | null |  |
| RowVersion | timestamp | not null |  |

### audit.AuditLogs

Who did what and when, including every view of another person's coordinates.

| Column | Type | Null | Keys |
|---|---|---|---|
| Id | bigint | not null | PK |
| OccurredAtUtc | datetime2 | not null |  |
| UserId | int | null |  |
| UserName | nvarchar(256) | null |  |
| Action | nvarchar(100) | not null |  |
| EntityType | nvarchar(100) | null |  |
| EntityId | nvarchar(50) | null |  |
| OldValues | nvarchar(max) | null |  |
| NewValues | nvarchar(max) | null |  |
| IpAddress | nvarchar(64) | null |  |
| UserAgent | nvarchar(512) | null |  |
| CorrelationId | nvarchar(64) | null |  |

### audit.LocationConsents

Acknowledgements of the location notice, by version.

| Column | Type | Null | Keys |
|---|---|---|---|
| Id | int | not null | PK |
| EmployeeId | int | not null | FK>Employees |
| NoticeVersion | nvarchar(20) | not null |  |
| AcknowledgedAtUtc | datetime2 | not null |  |
| IpAddress | nvarchar(64) | null |  |

### field.FieldAssignments

Visits assigned by a manager, with an optional destination geofence.

| Column | Type | Null | Keys |
|---|---|---|---|
| Id | int | not null | PK |
| AssigneeEmployeeId | int | not null | FK>Employees |
| AssignedByEmployeeId | int | not null | FK>Employees |
| DestinationName | nvarchar(150) | not null |  |
| DestinationAddress | nvarchar(300) | null |  |
| DestinationLatitude | decimal(9,6) | null |  |
| DestinationLongitude | decimal(9,6) | null |  |
| RadiusMeters | int | not null |  |
| Purpose | nvarchar(500) | not null |  |
| ExpectedDate | date | not null |  |
| ExpectedStartTime | time | null |  |
| ExpectedEndTime | time | null |  |
| Status | nvarchar(20) | not null |  |
| ResponseReason | nvarchar(300) | null |  |
| RespondedAtUtc | datetime2 | null |  |
| CreatedAtUtc | datetime2 | not null |  |
| CreatedBy | nvarchar(256) | null |  |
| UpdatedAtUtc | datetime2 | null |  |
| UpdatedBy | nvarchar(256) | null |  |
| IsDeleted | bit | not null |  |
| DeletedAtUtc | datetime2 | null |  |
| DeletedBy | nvarchar(256) | null |  |
| RowVersion | timestamp | not null |  |

### field.FieldVisits

Check-in/out of an assignment and its review.

| Column | Type | Null | Keys |
|---|---|---|---|
| Id | bigint | not null | PK |
| FieldAssignmentId | int | not null | FK>FieldAssignments |
| EmployeeId | int | not null | FK>Employees |
| CheckInUtc | datetime2 | not null |  |
| CheckInLatitude | decimal(9,6) | null |  |
| CheckInLongitude | decimal(9,6) | null |  |
| CheckInAccuracyMeters | decimal(10,2) | null |  |
| CheckInDistanceMeters | decimal(10,2) | null |  |
| CheckInRiskFlags | int | not null |  |
| CheckOutUtc | datetime2 | null |  |
| CheckOutLatitude | decimal(9,6) | null |  |
| CheckOutLongitude | decimal(9,6) | null |  |
| CheckOutAccuracyMeters | decimal(10,2) | null |  |
| DurationMinutes | int | null |  |
| Notes | nvarchar(1000) | null |  |
| ReviewStatus | nvarchar(20) | not null |  |
| ReviewComment | nvarchar(500) | null |  |
| ReviewedByEmployeeId | int | null | FK>Employees |
| ReviewedAtUtc | datetime2 | null |  |
| CreatedAtUtc | datetime2 | not null |  |
| CreatedBy | nvarchar(256) | null |  |
| UpdatedAtUtc | datetime2 | null |  |
| UpdatedBy | nvarchar(256) | null |  |

### org.Branches

Company branches.

| Column | Type | Null | Keys |
|---|---|---|---|
| Id | int | not null | PK |
| Code | nvarchar(20) | not null |  |
| Name | nvarchar(100) | not null |  |
| Address | nvarchar(300) | null |  |
| IsActive | bit | not null |  |
| CreatedAtUtc | datetime2 | not null |  |
| CreatedBy | nvarchar(256) | null |  |
| UpdatedAtUtc | datetime2 | null |  |
| UpdatedBy | nvarchar(256) | null |  |
| IsDeleted | bit | not null |  |
| DeletedAtUtc | datetime2 | null |  |
| DeletedBy | nvarchar(256) | null |  |
| RowVersion | timestamp | not null |  |

### org.Departments

Departments, optionally under a branch, with a head employee.

| Column | Type | Null | Keys |
|---|---|---|---|
| Id | int | not null | PK |
| Code | nvarchar(20) | not null |  |
| Name | nvarchar(100) | not null |  |
| Description | nvarchar(300) | null |  |
| BranchId | int | null | FK>Branches |
| HeadEmployeeId | int | null | FK>Employees |
| IsActive | bit | not null |  |
| CreatedAtUtc | datetime2 | not null |  |
| CreatedBy | nvarchar(256) | null |  |
| UpdatedAtUtc | datetime2 | null |  |
| UpdatedBy | nvarchar(256) | null |  |
| IsDeleted | bit | not null |  |
| DeletedAtUtc | datetime2 | null |  |
| DeletedBy | nvarchar(256) | null |  |
| RowVersion | timestamp | not null |  |

### org.Designations

Job titles.

| Column | Type | Null | Keys |
|---|---|---|---|
| Id | int | not null | PK |
| Name | nvarchar(100) | not null |  |
| Description | nvarchar(300) | null |  |
| IsActive | bit | not null |  |
| CreatedAtUtc | datetime2 | not null |  |
| CreatedBy | nvarchar(256) | null |  |
| UpdatedAtUtc | datetime2 | null |  |
| UpdatedBy | nvarchar(256) | null |  |
| IsDeleted | bit | not null |  |
| DeletedAtUtc | datetime2 | null |  |
| DeletedBy | nvarchar(256) | null |  |
| RowVersion | timestamp | not null |  |

### org.Employees

Employee master. One optional login (identity.Users) per employee. IsSampleData marks demo rows.

| Column | Type | Null | Keys |
|---|---|---|---|
| Id | int | not null | PK |
| EmployeeCode | nvarchar(20) | not null |  |
| FirstName | nvarchar(60) | not null |  |
| LastName | nvarchar(60) | not null |  |
| Email | nvarchar(256) | not null |  |
| Mobile | nvarchar(20) | null |  |
| EmergencyContact | nvarchar(150) | null |  |
| DateOfJoining | date | not null |  |
| DateOfExit | date | null |  |
| EmploymentType | nvarchar(20) | not null |  |
| Status | nvarchar(20) | not null |  |
| DepartmentId | int | not null | FK>Departments |
| DesignationId | int | not null | FK>Designations |
| BranchId | int | null | FK>Branches |
| ManagerId | int | null | FK>Employees |
| ShiftId | int | not null | FK>Shifts |
| AttendancePolicyId | int | not null | FK>AttendancePolicies |
| OfficeLocationId | int | null | FK>OfficeLocations |
| UserId | int | null | FK>Users |
| IsSampleData | bit | not null |  |
| CreatedAtUtc | datetime2 | not null |  |
| CreatedBy | nvarchar(256) | null |  |
| UpdatedAtUtc | datetime2 | null |  |
| UpdatedBy | nvarchar(256) | null |  |
| IsDeleted | bit | not null |  |
| DeletedAtUtc | datetime2 | null |  |
| DeletedBy | nvarchar(256) | null |  |
| RowVersion | timestamp | not null |  |

### org.OfficeLocations

Office geofences: centre, radius and maximum accepted GPS error.

| Column | Type | Null | Keys |
|---|---|---|---|
| Id | int | not null | PK |
| Name | nvarchar(100) | not null |  |
| Address | nvarchar(300) | null |  |
| BranchId | int | null | FK>Branches |
| Latitude | decimal(9,6) | not null |  |
| Longitude | decimal(9,6) | not null |  |
| RadiusMeters | int | not null |  |
| MaxAccuracyMeters | int | not null |  |
| IsActive | bit | not null |  |
| CreatedAtUtc | datetime2 | not null |  |
| CreatedBy | nvarchar(256) | null |  |
| UpdatedAtUtc | datetime2 | null |  |
| UpdatedBy | nvarchar(256) | null |  |
| IsDeleted | bit | not null |  |
| DeletedAtUtc | datetime2 | null |  |
| DeletedBy | nvarchar(256) | null |  |
| RowVersion | timestamp | not null |  |

### sched.AttendancePolicies

Which attendance methods are allowed and what happens outside a geofence.

| Column | Type | Null | Keys |
|---|---|---|---|
| Id | int | not null | PK |
| Name | nvarchar(100) | not null |  |
| AllowOfficeGps | bit | not null |  |
| AllowField | bit | not null |  |
| AllowRemote | bit | not null |  |
| OutsideGeofenceAction | nvarchar(20) | not null |  |
| AllowCheckInOnOffDays | bit | not null |  |
| MinMinutesBetweenCheckInAndOut | int | not null |  |
| IsDefault | bit | not null |  |
| IsActive | bit | not null |  |
| CreatedAtUtc | datetime2 | not null |  |
| CreatedBy | nvarchar(256) | null |  |
| UpdatedAtUtc | datetime2 | null |  |
| UpdatedBy | nvarchar(256) | null |  |
| IsDeleted | bit | not null |  |
| DeletedAtUtc | datetime2 | null |  |
| DeletedBy | nvarchar(256) | null |  |
| RowVersion | timestamp | not null |  |

### sched.Shifts

Working hours, grace, half-day threshold, break and weekly-off days.

| Column | Type | Null | Keys |
|---|---|---|---|
| Id | int | not null | PK |
| Name | nvarchar(100) | not null |  |
| StartTime | time | not null |  |
| EndTime | time | not null |  |
| GraceMinutes | int | not null |  |
| HalfDayThresholdMinutes | int | not null |  |
| BreakMinutes | int | not null |  |
| WeeklyOffDays | int | not null |  |
| IsDefault | bit | not null |  |
| IsActive | bit | not null |  |
| CreatedAtUtc | datetime2 | not null |  |
| CreatedBy | nvarchar(256) | null |  |
| UpdatedAtUtc | datetime2 | null |  |
| UpdatedBy | nvarchar(256) | null |  |
| IsDeleted | bit | not null |  |
| DeletedAtUtc | datetime2 | null |  |
| DeletedBy | nvarchar(256) | null |  |
| RowVersion | timestamp | not null |  |

## Backup and change rules

- Take a full backup before applying a migration to a shared or production database (`BACKUP DATABASE [IIPLAttendanceMonitoring] TO DISK = ...`).
- Production never applies migrations automatically (`Database:ApplyMigrationsOnStartup` is false outside Development); generate a script with `dotnet ef migrations script --idempotent` and review it.
- Historical attendance is corrected only by adding correction events through an approval workflow (planned), never by editing events.
