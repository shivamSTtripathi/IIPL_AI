# Project Charter — IIPL Attendance Monitoring System

| Field | Value |
|---|---|
| Project name | IIPL Attendance Monitoring System |
| Organization | IIPL |
| Document version | 1.0 (draft) |
| Date | 14-12-2026 |
| Status | Draft for review |
| Project sponsor | Managing Director, IIPL *(to confirm)* |
| Project owner / lead developer | *(to confirm)* |

## 1. Purpose

Replace manual WhatsApp IN/OUT reporting and disconnected biometric records with a secure, server-timestamped, GPS-assisted attendance platform that covers office, field and approved remote work, and gives management live, consolidated visibility and payroll-ready reports.

## 2. Business case

- Attendance claims today cannot be verified (WhatsApp "IN" may be sent while travelling).
- Field staff (audit, sales, client-site developers) cannot use the punch machine.
- Managers and the MD lack a consolidated or live view.
- Late, early-leave, overtime and missing-punch calculations are manual and error-prone.

Expected benefits: verifiable attendance, less manual calculation, real-time oversight, transparent field-work records, and a single source of truth reconciled with the biometric machine.

## 3. Objectives

1. Record check-in and check-out with authoritative server timestamps.
2. Validate office presence against configurable geofences, with risk indicators rather than automated accusations.
3. Support field visits with assignment-based check-in/out and transparent, consent-based tracking limited to working periods.
4. Calculate working hours and attendance status automatically from configurable shift policies.
5. Provide role-scoped dashboards (MD, manager, employee) with live updates.
6. Integrate biometric punch records (initially by file import).
7. Produce daily, monthly and payroll-ready reports with exports.
8. Enforce server-side role and permission security, auditing and DPDP-aligned privacy controls.

## 4. High-level scope

**In scope (overall):** identity and permissions; organization and employee management; office, field, remote and biometric attendance; location tracking with consent; shifts, breaks, leave, regularization; notifications; dashboards and live map; reports and exports; audit; IIS deployment; documentation.

**MVP scope:** login and roles, departments and employees, office geofence, office check-in/out with status engine, employee dashboard, field visit check-in/out, live MD dashboard, clearly marked sample data.

See `Problem-Statement-and-Scope.md` for detail and out-of-scope items.

## 5. Approach

- Clean Architecture modular monolith on .NET 10 / ASP.NET Core 10 with SQL Server; module boundaries prepared for later extraction into services.
- Incremental, approval-controlled steps (see `TASK_TRACKER.md`). No step starts without the owner's explicit approval.
- Documentation produced incrementally and kept in sync with what is actually implemented.

## 6. Milestones

| # | Milestone | Exit summary |
|---|---|---|
| M1 | Requirements and architecture | Docs reviewed; MVP requirements have IDs |
| M2 | Solution foundation | Clean build, tests run, health check, DB via approved migration |
| M3 | Identity and organization | Role-based login; employees and departments managed |
| M4 | Core attendance | Geofenced check-in/out with correct status and hours |
| M5 | Field attendance and GPS | Field visits and consent-based tracking working over HTTPS |
| M6 | Dashboards and real time | Live MD and manager dashboards, role-filtered map |
| M7 | Supporting modules | Leave, breaks, regularization, notifications |
| M8 | Reporting and integration | Reports, exports, audit viewer, biometric import |
| M9 | Testing and security | Tests green, security checklist complete |
| M10 | Deployment and delivery | IIS deployment, UAT sign-off, MD demo |

No calendar dates are fixed; sequencing is dependency-based.

## 7. Constraints

- Browser-based first release: background location tracking is not possible when the browser is closed or suspended.
- Geolocation requires HTTPS in production.
- Development database is SQL Server 2025 Express LocalDB; production server to be confirmed.
- Compliance with the Digital Personal Data Protection Act, 2023 and its Rules must be reviewed by IIPL HR/legal.

## 8. Key risks (summary)

GPS spoofing and indoor inaccuracy; browser background limits; unknown biometric machine capabilities; legal review of tracking; scope size. Full register in `docs/00-Step1-Analysis-Report.md` section 12.

## 9. Success criteria

- WhatsApp IN/OUT reporting can be retired for pilot users.
- Attendance status and working hours match a hand-checked sample month.
- MD dashboard reflects check-ins within seconds.
- No location data is collected outside approved periods, and every third-party view of location history is audited.

## 10. Approval

| Role | Name | Decision | Date |
|---|---|---|---|
| Sponsor (MD) | | | |
| Project owner | | | |
