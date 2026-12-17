# TrackSure AU completion report

TrackSure AU delivers the university transport workflows in the semester scope. Administrators manage routes, stops, schedules, fleet and user accounts. Drivers manage their own trip assignments and mark attendance. Students view their transport information and their own attendance history.

## Delivery and verification

- The Visual Studio 2022 solution is at the repository root. The web project is under `src/TrackSure.AU`, and the xUnit tests are under `tests/TrackSure.AU.Tests`.
- The Release build succeeded with zero compiler warnings and errors. All 27 tests passed against the dedicated Supabase development project. The database accepted all migrations, and EF Core reported no pending model changes.
- The HTTPS browser workflow covered administrator edits, driver trip start and completion, manual attendance, student visibility, and cross-role access denial. The dashboard layout was checked at desktop and mobile widths.
- PostgreSQL enforces assignment overlap, boarding-list membership and attendance uniqueness. The application checks role and record ownership on the server.
- The required Visual Studio toolchain determined the .NET 9 target. That target is outside Microsoft's support window. [Microsoft .NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy)
- First-administrator credentials are chosen locally using the one-time setup command. The [setup and demonstration guide](README.md) covers running the app and setting up a separate development checkout.

## Published milestones

| Milestone | Commit |
| --- | --- |
| 1. Application foundation | `d5084b6` |
| 2. Supabase and database | `84f1bb3` |
| 3. Identity and access control | `a2fe11b` |
| 4. Administrator dashboard | `8a39811` |
| 5. Student management | `afc8ac7` |
| 6. Driver and fleet management | `50b1411` |
| 7. Route stops and schedules | `f9f5892` |
| 8. Trip assignments and transitions | `c33c62c` |
| 9. Manual attendance | `459db0d` |
| 10. Driver and student dashboards | `2e33a5e` |
| 11. Workflow verification and refinements | `9f7f365` |
| 12. Delivery documentation | Delivery commit on `main` |

The delivery commit is published on [the private TrackSure AU repository](https://github.com/gyarados1865/TrackSure-AU).
