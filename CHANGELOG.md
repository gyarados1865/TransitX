# Changelog

## Notifications

- Added a notification bell with an unread count and the five latest notices, a Notifications sidebar link and a full inbox with All and Unread filters, Mark all as read and a confirmed Clear read.
- Notified members about signups awaiting review, account approval, trip assignment and changes, trip start, completion and cancellation, attendance marks and password changes.
- Added notification settings to turn trip, attendance, route and announcement notices on or off.
- Kept the unread count current while a page stays open.
- Restyled the initials avatar in ink and amber and refreshed cached copies.

## Interface redesign

- Redesigned every page in a warm off-white, ink and amber style based on a transport landing page reference, with matching dark colours.
- Rebuilt the landing page with a photo hero, an about section, how-it-works steps, feature tiles, portal cards and a join banner. Added ten licensed photographs; see [Image credits](IMAGE_CREDITS.md).
- Added entrance, scroll, hover and route animations that respect the reduced-motion setting.
- Added an account menu with My profile, Settings and Log out, and a confirmation before signing out.
- Added a show-password button to every password field.
- Added a Settings page with Light, Dark and Match device themes and the password change form.
- Replaced the phone-width bottom tab bar with a collapsible web menu.

## Rename to TransitX

- Renamed the product from TrackSure AU to TransitX across the interface, logo, documentation, solution, projects and namespaces.
- The connection string setting is now `ConnectionStrings:TransitX` (`ConnectionStrings__TransitX` on deployment), and the database test switch is `TRANSITX_RUN_DATABASE_TESTS`.

## Profile settings

- Added a profile settings page for every role, opened from the name and picture in the portal header. Members can change their name, phone number and password, and upload or remove a profile picture (JPEG, PNG or WebP up to 1 MB).
- Added migration `20261217225110_AddProfilePictures` for the new `ProfilePictures` table.

## Logo and themes

- Added the TransitX logo: a route-to-pin mark used in both headers and as the site icon.
- Added light and dark themes with a header toggle. The choice is remembered per browser, and a first visit follows the device setting.

## Interface cleanup

- Removed the administrator **Transport accounts** page. Student and Driver accounts now come only from signup and administrator approval.
- Removed the bare `/signup` chooser. Unknown signup portals return to the portal list.
- Removed duplicate links and buttons from the public header, home page, sign-in, account help and administrator pages.

## Portal signup and approvals

- Added Student and Driver self-signup with password confirmation and approval before sign-in.
- Added administrator review, student route assignment, and approval or decline of pending applications.
- Added the `RegistrationRequests` table migration and a per-address limit on signup submissions.

## Portal redesign

- Added dedicated Student, Driver and Administrator sign-in pages and account access guidance.
- Applied Material You-inspired typography, tonal surfaces and navigation across the public site and signed-in portals.

## Milestone 12

- Published the Visual Studio setup guide, demonstration steps and project completion report.

## Milestone 11

- Verified the three-role HTTPS browser workflow and the full database regression suite.
- Improved sign-in feedback, optional phone validation, mobile layout and visibility of completed trips.

## Milestone 10

- Completed driver and student dashboards with live assignments, schedules and attendance.
- Displayed upcoming trips using the configured university time zone.

## Milestone 9

- Added manual attendance, boarding lists captured at trip start, and personal attendance history.
- Added database roster membership enforcement and protection against conflicting attendance edits.

## Milestone 8

- Added trip assignments, optional schedule selection, cancellation and driver start and completion.
- Enforced bus and driver overlap limits and single ongoing trips in PostgreSQL.

## Milestone 7

- Added route and stop management, fixed stop positions and recurring route schedules.

## Milestone 6

- Added driver profile and access management, bus records and recent vehicle assignments.
- Prevented taking assigned buses or drivers out of service while scheduled or ongoing trips still use them.

## Milestone 5

- Added student directory search, route and department filters, profile editing and reversible account deactivation.

## Milestone 4

- Added a responsive portal shell with role-aware navigation and reusable dashboard components.
- Added the administrator dashboard with live transport counts, trip activity and attendance summaries.

## Milestone 3

- Added Identity sign-in, sign-out and protected Admin, Driver and Student views.
- Added local first-administrator setup and protected creation of accounts with driver or student profiles.
- Tested sign-in and access rules against the Supabase development database.

## Milestone 2

- Added the PostgreSQL transport and Identity schema, the initial EF Core migration and secure configuration for Supabase.
- Added hosted integration tests for bus CRUD and the capacity constraint.

## Milestone 1

- Established the TransitX Blazor Interactive Server foundation and Visual Studio solution.
- Recorded the development milestones and initial schema requirements.
