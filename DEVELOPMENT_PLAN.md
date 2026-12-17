# TransitX development plan

The completed project, test results, and published milestones are documented in the [completion report](COMPLETION_REPORT.md).

The post-delivery interface update covers separate portal entry points, role-specific sign-in, account access guidance, and consistent styling for wide and narrow browser windows.

The signup update adds separate Student and Driver forms, an administrator review queue, and transactional activation and route assignment.

| Milestone | Work | Verification |
| --- | --- | --- |
| 1. Initialize | Establish the Visual Studio solution, Interactive Server app, repository and documentation. | Clean build, local HTTP smoke test and verified private GitHub push. |
| 2. Database | Provision a dedicated Supabase development database. Add the Identity user and transport entities, Npgsql, an EF context and migrations. Define indexes and restrictive foreign keys. | Apply migrations and run CRUD smoke tests against Supabase. |
| 3. Identity | Provide login and logout, initial administrator provisioning and admin-controlled accounts. Apply role and ownership checks through server services. | Test sign-in, sign-out, deactivation and cross-role access denial. |
| 4. Admin dashboard | Build the responsive navigation shell and shared UI components. Query statistics and recent activity. | Compare summaries against stored records and review wide and narrow browser layouts. |
| 5. Students | Add profile management, unique registration numbers, route assignment, search, filters and pagination. | Verify create, edit, deactivation, validation and admin access. |
| 6. Drivers and buses | Add licensed driver accounts and the fleet registry. Enforce registration uniqueness and positive capacity. | Verify CRUD, validation, deactivation and assignment restrictions. |
| 7. Routes and schedules | Manage routes, ordered stops and recurring service windows. | Verify stop order and schedule validation. |
| 8. Trips | Assign a driver, vehicle and route. Support scheduled, in-progress, completed and cancelled states. Protect assignments against overlapping writes. | Test concurrent assignment conflicts, allowed transitions and driver ownership. |
| 9. Attendance | Show eligible students per trip, save Present/Absent in bulk and retain one record per trip and student. | Exercise duplicate prevention, route eligibility, ownership and history. |
| 10. Role dashboards | Finish driver assignments and student profile, transport, schedules, trips and attendance views. | Test representative journeys for both roles. |
| 11. QA | Run regression coverage against PostgreSQL and refine accessibility, feedback and responsiveness. | Build, automated tests and browser workflow verification. |
| 12. Delivery | Document Visual Studio setup, migrations, account provisioning, testing and demonstration. | Recheck clean checkout, final build and published commit. |

Use one EF context per service operation. Keep trip scheduling rules in services backed by database safeguards. Prefer deactivation for records referenced by trip or attendance history.
