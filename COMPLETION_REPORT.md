# TransitX completion report

TransitX delivers the university transport workflows in the semester scope for Air University, Islamabad. Administrators manage routes, stops, schedules, fleet, user accounts and announcements. Drivers plan their route's stops on a map, manage their trip assignments, see their riders and mark attendance. Students pin their home to get the nearest stop, see pickup times, upcoming trips and announcements, and review their own attendance history. Students and drivers can apply for an account, and an administrator approves each application before the account is activated.

## Delivery and verification

- The Visual Studio 2022 solution is at the repository root. The web project is under `src/TransitX`, and the xUnit tests are under `tests/TransitX.Tests`.
- The Release build succeeded with zero compiler warnings and errors. All 27 tests passed against the dedicated Supabase development project. The database accepted all migrations, and EF Core reported no pending model changes.
- The HTTPS browser workflow covered administrator edits, driver trip start and completion, manual attendance, student visibility, and cross-role access denial. The dashboard layout was checked at desktop and narrow browser widths.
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
| 12. Delivery documentation | `52dffa5` |

The delivery commit is published on [the private TransitX repository](https://github.com/gyarados1865/TrackSure-AU).

## Post-delivery updates

| Update | Verification | Commit |
| --- | --- | --- |
| Portal redesign | Release build, 30 tests, and Edge checks of navigation, sign-in and viewport fit at 1280 and 390 pixels. | `dcbc101` |
| Student and Driver signup with administrator approval | Release build with zero warnings and errors, all 34 tests against Supabase, the EF model check, and browser checks of both signup forms at 1280 and 375 pixels. | `0c83944` |
| Removed direct account creation and duplicate links | Release build and full test suite. | `c04ecca` |
| Logo and light and dark themes | Release build and full test suite. | `daf2016` |
| Profile settings and profile pictures | Release build and full test suite. | `cea0e65` |
| Renamed TrackSure AU to TransitX | Release build and full test suite. | `b3c6b19` |
| Photo-led redesign with motion, account menu, sign-out confirmation and show-password buttons | Release build and 59 tests, with layout checks at 375 pixels. | `01475af` |
| Notifications with a bell, inbox and preferences | Release build, 67 tests, the EF model check, and browser checks of the bell, inbox and settings. | `c23a6b7` |
| Route maps with calculated stop times and nearest-stop assignment | Release build, 81 tests, the EF model check, and browser checks of the driver editor, the student home pin and the dashboard map at 1280 and 375 pixels in both themes. | `711dc9a` |
| Portal tabs, student trips and driver riders | Release build, 85 tests, and browser checks of the tabs, trips and riders pages at 1280 and 375 pixels. | `752bd4c` |
| Render deployment at [transitx-xhcr.onrender.com](https://transitx-xhcr.onrender.com) | Release build, 104 tests, a local Production run with database-stored keys that kept a sign-in across a restart, and checks of the live site: health check, HTTPS redirect, HSTS, pages, assets, the login form and a database round trip. | `c4e5c72` |
| Illustrated avatars | Release build, 102 tests, the EF model check, and browser checks of the avatar picker at 1280 and 375 pixels. | `0544033` |
| Announcements and attendance CSV export | Release build, 101 tests, the EF model check, an HTTP test of the administrator pages and CSV download, and browser checks of the student and driver views. | `c303dde` |

Route timing comes from OpenStreetMap road data through OSRM, with a distance estimate as a fallback. The public OSRM servers accept only TLS 1.3, which Windows 10 cannot negotiate, so on Windows 10 the editor's browser fetches the route and the server checks it before saving. Home pins are visible only to their student. [Third-party notices](THIRD_PARTY_NOTICES.md)

Signup leaves the account inactive and without a role until an administrator approves it. Approval creates the matching profile in the same transaction. Student approval requires an active route. The scope's rule that administrators control account creation and role assignment still holds.
