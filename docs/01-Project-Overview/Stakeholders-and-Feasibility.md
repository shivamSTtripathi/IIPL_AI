# Stakeholder Analysis and Feasibility Study — IIPL Attendance Monitoring System

_Version 1.0 (draft) · 14-12-2026_

## 1. Stakeholder analysis

| Stakeholder | Interest | Influence | Needs from the system | Engagement |
|---|---|---|---|---|
| Managing Director (MD) | High | High | Organization-wide live view, trends, executive reports | Approves scope, reviews demo at milestones |
| Super Administrator / IT | High | High | Configuration, security, roles, geofences, backups | Reviews each technical step |
| Administrator | High | Medium | Day-to-day configuration and user management | UAT participant |
| HR Manager | High | High | Onboarding, leave, regularization, monthly and payroll exports; privacy compliance | Defines policies (grace, leave, retention); signs off privacy notice |
| Department Managers / Team Leaders | High | Medium | Team attendance, approvals, field assignment oversight | UAT participants |
| Auditors / Sales / Field employees | High | Low–Medium | Simple field check-in/out, clear tracking indicator, visit history | Pilot users for field module |
| Developers / office employees | Medium | Low | Fast punch, own history, leave and correction requests | Pilot users for office module |
| Accounts | Medium | Medium | Payroll-ready attendance data | Reviews export format |
| Reporting Viewer | Low | Low | Read-only reports | Informed |
| Legal / compliance advisor | Medium | High | DPDP Act 2023 and Rules alignment, notices, retention | Reviews before production |
| Biometric machine vendor | Low | Medium | — | Source of integration documentation |

### Key concerns to manage
- **Employee trust:** tracking must be visibly limited to work periods; employees can see their own data.
- **Manager accuracy:** GPS risk flags are indicators, not proof.
- **HR workload:** corrections go through an approval workflow that preserves original records.

## 2. Feasibility study

### 2.1 Technical feasibility — **Feasible**
- Verified tools on the development PC: .NET SDK 10.0.401, dotnet-ef 10.0.16, Visual Studio Community 2026, SQL Server 2025 Express LocalDB with working connectivity.
- All core features use mature, supported technology (ASP.NET Core, EF Core, Identity, SignalR, browser Geolocation API, Leaflet).
- **Limitations:** browser location cannot run in the background or after the tab closes; indoor GPS can be inaccurate; GPS can be spoofed. These are mitigated by honest UI, risk flags, biometric reconciliation, and a future native app.
- Biometric integration feasibility depends on the machine model (pending).

### 2.2 Operational feasibility — **Feasible with change management**
- Employees already report IN/OUT daily; replacing a WhatsApp message with one button is a small behaviour change.
- Field staff need smartphones with location enabled and a short orientation.
- HR must define policies (grace, half-day, leave, retention) before go-live.
- A pilot with one or two departments is recommended before company-wide rollout.

### 2.3 Economic feasibility — **Favourable**
- Development stack and most libraries are free/open source (MIT/Apache). Commercial libraries (MediatR, AutoMapper) are avoided by default.
- Hosting: one Windows server with IIS and SQL Server Express is sufficient for the expected size; SQL Server Express has a 10 GB per-database limit, which needs monitoring if location history grows (retention policy mitigates this).
- Possible small recurring costs: TLS certificate (free via Let's Encrypt possible), domain, map tile provider for production volume, SMTP/SMS service.
- Benefit: reduced manual attendance processing and more reliable payroll input.

### 2.4 Legal and privacy feasibility — **Feasible with review**
- Location data is personal data under the Digital Personal Data Protection Act, 2023. The design applies notice, purpose limitation, minimisation, access restriction, audit and retention.
- A policy notice or consent is not a substitute for IIPL reviewing its actual legal obligations. HR/legal review is required before production.

### 2.5 Schedule feasibility — **Feasible, dependency-based**
- No fixed deadline. An MVP is reachable in roughly 20 approval-controlled steps; the full roadmap is 50 steps (see `TASK_TRACKER.md`).

## 3. Conclusion

The project is technically, operationally and economically feasible as a browser-first modular monolith, provided IIPL supplies policy details, office coordinates and biometric machine information, and completes a legal review of location tracking before production use.
