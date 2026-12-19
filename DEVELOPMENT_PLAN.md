# TransitX development plan

The completed project, test results, and published milestones are documented in the [completion report](COMPLETION_REPORT.md).

The post-delivery interface update covers separate portal entry points, role-specific sign-in, account access guidance, and consistent styling for wide and narrow browser windows.

The signup update adds separate Student and Driver forms, an administrator review queue, and transactional activation and route assignment.

The account-validation update hardens all account/profile input paths with shared name, phone and password rules, keeping browser hints and server-side validation consistent.

Its follow-up validation pass adds the local phone prefix, six-digit registration-number and semester-range rules, plus inline screen-reader-friendly field errors.

Later post-delivery updates, each built, tested against Supabase, checked in the browser and pushed as its own commit:

| Update | Work | Verification |
| --- | --- | --- |
| Rename and redesign | Rename the product to TransitX. Add the logo, light and dark themes, profile pictures, photographs, scroll motion, the account menu, sign-out confirmation and show-password buttons. | Theme, password-toggle and landing-page tests. Layout checks at 1280 and 375 pixels. |
| Notifications | Store per-user notifications for signups, approvals, trips, attendance, routes and password changes, with mute preferences. Add the bell, inbox and unread polling. | Ownership, mute, link-safety and relative-time tests. Browser check of the bell and inbox. |
| Route maps | Place stops on a Leaflet map. Plan road routes to Air University with OSRM, with a checked browser fallback and a distance estimate. Calculate stop times both ways. Assign each student's nearest stop from a private home pin. | Timetable, routing, plausibility and authorization tests. Browser checks of the editor and home pin. |
| Portal tabs | Add tabs for students and drivers, a student Trips page and a driver Riders page. | Service and rendering tests. Phone-width check. |
| Announcements and export | Let administrators publish announcements by audience. Add CSV attendance export for administrators and students. | Audience, notification, CSV-safety and HTTP download tests. |

The requirements update moves planning to drivers and review to the office, delivered in this order:

| Part | Work | Verification |
| --- | --- | --- |
| Driver routes (done) | Approval states on routes, schedules and trips. Drivers create one route, set their home and stops, and submit it. The office approves, disapproves or deletes routes and no longer edits them. | Route workflow, timetable and HTTP page tests. Browser check of the driver route. |
| Driver schedules and trips (done) | Drivers request morning and evening schedules and trips on their approved route with their bus. The office approves, disapproves or deletes them, and only approved trips run. | Approval, overlap and visibility tests. |
| Office review (done) | Request counts beside the admin menu, deletion of students, drivers and routes without history, view-only attendance with export, and a bus assigned when a driver is approved. | Service and HTTP page tests. |
| Student home at signup (done) | Students pin their home when they apply, and approval assigns the nearest stop on an approved route. | Signup and approval tests, browser check of the signup map. |

A second update returns planning to the office and fixes the university's hours, delivered in this order:

| Part | Work | Verification |
| --- | --- | --- |
| Bus warning (done) | Approving a driver when no bus is free warns the office on the page and in notifications, and the Buses menu counts drivers waiting for a bus. | Signup approval and fleet tests. |
| Office plans routes (done) | The office creates routes, places and orders stops on the map, and assigns a driver. Drivers no longer set a home or edit routes, and runs start at the first stop. | Route workflow and authorization tests. Browser check of the editor. |
| Place search (done) | Search for a place on the stop map and add it as a stop; a clicked point is named from its address. | Parsing, service-area and editor tests. Browser check. |
| Fixed university hours (done) | Morning runs reach campus at 9:00 AM and evening runs leave at 4:00 PM. Stop times are worked out from the route plan; the office assigns schedules and trips, and is told when a route cannot meet the times. | Timing, schedule and trip tests. |
| 12-hour times (done) | Every portal shows times as AM/PM. | Rendering tests and browser check. |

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
