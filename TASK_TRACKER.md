# TASK_TRACKER — IIPL Attendance Monitoring System

Working mode (from 14-12-2026, owner's instruction): build continuously without per-step approval, using the recommended defaults below; report at milestones. Destructive database operations and anything outside this project still need explicit approval.

Legend: ✅ Done · 🟠 Partly done (see note) · 🔵 In progress · ⬜ Pending

_Last updated: 14-12-2026 (MVP milestone)_

## Decisions

| # | Decision | Choice | Status | Blocks |
|---|---|---|---|---|
| D1 | Git branch | Work on `14122026`; local commits only, no push | Decided 14-12-2026 | — |
| D2 | Database | New `IIPLAttendanceMonitoring` on LocalDB (created 14-12-2026 by migration `InitialCreate`); `IIPLAttendanceDB` untouched | Decided 14-12-2026 | — |
| D3 | MediatR / AutoMapper | MIT-only: application services + manual mapping | Decided 14-12-2026 | — |
| D4 | Documentation depth | MVP-scope documents, expanded per release | Decided 14-12-2026 | — |

## Information requested from IIPL (non-blocking for Steps 2–11)

| # | Item | Status |
|---|---|---|
| I1 | Office address(es) and GPS coordinates; number of branches | Open |
| I2 | Biometric machine brand, model, firmware, software, export options | Open |
| I3 | Headcount now / in 2 years; number of field staff | Open |
| I4 | Grace period and half-day rule | Open (default 10 min, < 4 h) |
| I5 | Break policy | Open (default 60 min unpaid lunch) |
| I6 | Weekly offs and holiday list | Open (default Sunday) |
| I7 | Overtime rules | Open |
| I8 | Leave types and entitlements | Open |
| I9 | WFH policy | Open |
| I10 | Employee ID format | Open (default `IIPL-0001`) |
| I11 | Personal vs company phones | Open |
| I12 | Email (SMTP) provider; SMS needed in v1? | Open |
| I13 | Hosting target and HTTPS domain | Open |
| I14 | Location data retention period; HR/legal reviewer for privacy notice | Open (default 90 days) |
| I15 | Payroll software and export format | Open |

## Steps

### Milestone 1 — Requirements and architecture
| Step | Title | Status |
|---|---|---|
| 1 | Project analysis, environment verification, implementation plan | ✅ Approved 14-12-2026 |
| 2 | Save planning files (tracker, progress log, Step 1 report, project overview docs) | ✅ Approved 14-12-2026 |
| 3 | SRS v1 (`docs/02-SRS/SRS-v1-MVP.md`) with FR/NFR IDs | ✅ Done 14-12-2026 |
| 4 | Architecture + SDD (`docs/03-SDD`, `docs/04-Architecture`) | ✅ Done 14-12-2026 (SDD + `docs/04-Architecture/Architecture-Overview.md`) |
| 5 | Database design: data dictionary + ERD (`docs/07-ERD`, `docs/09-Database`) | ✅ Done 14-12-2026 (`docs/09-Database/Database-Design.md`, ERD in Mermaid) |
| 6 | DFD Level 0/1/2 (`docs/05-DFD`) | ⬜ |
| 7 | UML diagrams (`docs/06-UML`) | ⬜ |

### Milestone 2 — Solution foundation
| Step | Title | Status |
|---|---|---|
| 8 | Solution + projects + references + build props | ✅ Done |
| 9 | Logging, exception handling, config, health checks, OpenAPI, security headers | ✅ Done (Serilog, ProblemDetails, health checks, OpenAPI/Scalar, CSP and security headers) |
| 10 | EF Core DbContext, audit interceptor, soft delete, outbox; first migration + DB creation (explicit approval) | 🟠 Done except the outbox (DbContext, audit interceptor, soft delete, migration, DB created) |
| 11 | Architecture tests + GitHub Actions CI | ✅ Done (architecture tests + `.github/workflows/ci.yml`; CI not yet run on GitHub) |

### Milestone 3 — Identity and organization
| Step | Title | Status |
|---|---|---|
| 12 | Identity + cookie login + seeded Super Admin | ✅ Done |
| 13 | JWT + refresh-token rotation | ✅ Done |
| 14 | Permissions + policy authorization + data scopes + admin UI | ✅ Done |
| 15 | Departments, branches, designations | ✅ Done |
| 16 | Employee onboarding, ID generation, hierarchy | ✅ Done |
| 17 | Office locations and geofence configuration | ✅ Done |

### Milestone 4 — Core attendance
| Step | Title | Status |
|---|---|---|
| 18 | Attendance domain + status engine + unit tests | ✅ Done |
| 19 | Geofence/distance service + risk flags | ✅ Done |
| 20 | Check-in/out API | ✅ Done |
| 21 | Employee punch UI | ✅ Done |
| 22 | Attendance history + calendar + recompute job | ✅ Done |

### Milestone 5 — Field attendance and GPS
| Step | Title | Status |
|---|---|---|
| 23 | Field assignments | ✅ Done |
| 24 | Field visit check-in/out + review | ✅ Done |
| 25 | Consent + tracking sessions + indicator | 🟠 Consent notice done; tracking sessions not built (MVP uses one-shot location only) |
| 26 | Location history, access audit, retention | 🟠 Location access audit done; retention job pending |

### Milestone 6 — Dashboards and real time
| Step | Title | Status |
|---|---|---|
| 27 | SignalR hub | ✅ Done |
| 28 | MD dashboard | ✅ Done |
| 29 | Manager dashboard + live activity | ✅ Done |
| 30 | Live map | ⬜ |
| 31 | UI polish, themes, small 3D visual | 🟠 Dark/light themes done; 3D visual not built |

### Milestone 7 — Supporting modules
| Step | Title | Status |
|---|---|---|
| 32 | Breaks | ⬜ |
| 33 | Regularization | ⬜ |
| 34 | Leave management | ⬜ |
| 35 | Holidays, weekly offs, flexible shifts | ⬜ |
| 36 | Notifications | ⬜ |
| 37 | WFH approval | ⬜ |

### Milestone 8 — Reporting and integration
| Step | Title | Status |
|---|---|---|
| 38 | Core reports | ⬜ |
| 39 | Excel/CSV/PDF export | ⬜ |
| 40 | Audit log viewer | ✅ Done |
| 41 | Biometric CSV import, mapping, dedupe | ⬜ |
| 42 | Reconciliation report | ⬜ |

### Milestone 9 — Testing and security
| Step | Title | Status |
|---|---|---|
| 43 | Test gaps + SignalR tests | 🟠 Unit, architecture, API integration and web smoke tests done; SignalR tests pending |
| 44 | Security review | ⬜ |
| 45 | Performance | ⬜ |

### Milestone 10 — Deployment and delivery
| Step | Title | Status |
|---|---|---|
| 46 | IIS deployment | ⬜ |
| 47 | Backup/restore + migration scripts | ⬜ |
| 48 | Production configuration + HTTPS | ⬜ |
| 49 | UAT + manuals | ⬜ |
| 50 | MD demo and presentation | ⬜ |
