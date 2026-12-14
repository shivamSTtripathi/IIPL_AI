# Problem Statement, Objectives and Scope — IIPL Attendance Monitoring System

_Version 1.0 (draft) · 14-12-2026_

## 1. Current situation

| Aspect | Today |
|---|---|
| Office hours | 10:00 AM – 6:00 PM, 8 hours subject to break policy |
| Attendance capture | Physical biometric punch machine + manual IN/OUT messages in a WhatsApp group |
| Field staff | No way to record attendance outside the office |
| Management view | No consolidated or real-time dashboard |
| Calculations | Manual late/early/overtime/missing-punch work |
| Data sources | Biometric and WhatsApp records are disconnected |

## 2. Problem statement

IIPL cannot reliably verify when and where employees start and end work. Office attendance claims can be made before arrival, field and remote work goes unrecorded, and managers spend time consolidating and calculating attendance by hand without a trustworthy single source of truth.

### Specific problems
1. IN messages sent while still travelling.
2. Punch machine unusable for field work.
3. Auditors and sales staff frequently work at external sites.
4. Developers may work remotely or at client sites.
5. No consolidated manager view.
6. No location record for authorized field assignments.
7. Manual attendance calculation.
8. Late arrivals, early departures, overtime and missing punches hard to manage.
9. No cross-department comparison.
10. Biometric and manual records disconnected.

## 3. Objectives

| ID | Objective | Measure |
|---|---|---|
| OBJ-01 | Verifiable check-in/out | Server timestamp + GPS + geofence result stored for every office punch |
| OBJ-02 | Field attendance | Every field visit linked to an assignment with check-in/out coordinates and duration |
| OBJ-03 | Transparent tracking | Tracking only in approved sessions, with visible indicator and audited access |
| OBJ-04 | Automatic calculation | Status, worked hours, late/early minutes computed from policy |
| OBJ-05 | Live oversight | Dashboards update in near real time |
| OBJ-06 | Consolidation | Biometric punches imported and reconciled |
| OBJ-07 | Reporting | Daily, monthly and payroll-ready exports |
| OBJ-08 | Security & privacy | Server-side RBAC, audit logging, DPDP-aligned controls |

## 4. Scope

### 4.1 In scope — MVP (first demonstrable release)
- Login with individual accounts, roles and configurable permissions (server-side enforced).
- Departments, branches, designations, employees, reporting hierarchy.
- Office location and geofence configuration.
- Office GPS check-in/check-out with server time, geofence validation, duplicate prevention and risk flags.
- Standard shift (10–6) with grace period; daily status engine (Present, Late, Half Day, Absent, Incomplete).
- Employee dashboard: punch button, timer, today's status, history, monthly calendar.
- Field assignments and field visit check-in/check-out with manager review.
- MD dashboard with KPI cards, department chart and live activity list via SignalR.
- Sample seed data, clearly labelled as sample.

### 4.2 In scope — later releases
- Continuous consent-based location tracking during field sessions; location history; retention purge.
- Live workforce map.
- Break management, leave management, attendance regularization, WFH approval.
- Holidays, weekly offs, flexible shifts.
- In-app and email notifications; optional SMS.
- Reports with Excel/CSV/PDF export; payroll-ready monthly export.
- Audit log viewer; location-access log.
- Biometric device registry, CSV/Excel import, ID mapping, dedupe, reconciliation.
- Observability (OpenTelemetry), CI/CD, IIS deployment, optional Docker.

### 4.3 Out of scope
- Payroll calculation (only payroll-ready exports).
- Covert monitoring of any kind: hidden or background tracking without consent, keylogging, webcam, screen capture.
- Location tracking outside approved working periods or assignments.
- Native Android/iOS apps in the first release (integration path documented for later).
- Direct writes to the biometric machine or its database unless officially supported and authorized.
- Facial recognition or other biometric capture by the application.
- Automated disciplinary decisions based on GPS risk flags.
- Legal advice on DPDP compliance (IIPL HR/legal responsibility).

## 5. Assumptions
- Single company with one main office initially; multi-branch supported by design.
- Users access the system through modern browsers on phones and PCs over HTTPS.
- Default policy: 10-minute grace, 60-minute unpaid lunch, Sunday weekly off, half day below 4 worked hours (to be confirmed by HR).
- Fewer than ~500 employees in the medium term.
- Biometric integration starts with file import.

## 6. Dependencies
- Office coordinates and branch list.
- Biometric machine model and export capability.
- HTTPS hosting and certificate.
- SMTP account for email.
- HR/legal approval of the location-tracking notice and retention policy.
