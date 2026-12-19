# Changelog

## 12-hour times

- Every time in the portals, notifications and the attendance CSV is shown on the 12-hour clock with AM or PM, such as 8:40 AM and 4:00 PM. This includes timetables, trip tables, dashboards, announcements and stop pickups and drop-offs.

## Fixed university hours, assigned by the office

- Every morning run reaches Air University at 9:00 AM. Its start and each pickup are worked back from the road travel time between stops (a bus is taken as 25% slower than a car, with a minute at each stop). Every evening run leaves at 4:00 PM, and each drop-off is worked forward. The two directions are calculated separately. Nothing is typed in, and the hours can be changed under `Campus` in the settings.
- The office adds each route's morning and evening schedules on the Schedules page, and can take them out of service, put them back or delete them. It assigns trips on the Trips page by route, morning, evening or both, for a date or a range, using the route's driver and bus. Drivers no longer request schedules or trips: they see them, and start, complete or cancel their trips.
- When a route's stops change, its schedules and the trips still to run move to the new times, and riders are told. A route too long to reach campus by 9:00 AM from a 6:00 AM first pickup, or to finish its evening run by 7:00 PM, is refused with the reason. The editor shows a warning and the office is notified, so it can change the route.
- The route editor, the driver's route and riders pages, and the student's route page show each stop's morning pickup and evening drop-off times.

## Place search on the stop map

- The office's stop editor has a **Find a place** search. Type a place, road, area, market or landmark and choose one of the matches inside the service area. The map moves there and a new stop starts at that point, already named after the place and its address.
- Clicking the map to add a stop also looks up the address of that point and fills in the stop's name and landmark, which the office can change before adding it. The address is saved with the stop's latitude and longitude.
- `/admin/routes?route=ID` opens that route's editor directly.

## Office plans routes

- The transport office plans every route again. **New route** on the Routes page names it and picks its driver, then the map editor adds, moves, renames, removes and reorders stops. **Find best order** arranges them into the shortest run that ends at Air University. The office puts the route in service, takes it out of service or deletes it.
- Drivers no longer set a home or edit routes. My route shows the route the office assigned, read-only. Each driver has at most one route, and the office can move a route to another driver when it has no upcoming trips. Both drivers are notified.
- Morning runs start at the first stop and end at Air University, and evening runs leave Air University and visit the stops in reverse. The driver home pin and its database columns are removed.

## Bus warning

- Approving a driver when every bus in service already has a driver still works, but the office is warned on the page and every administrator gets a notification. The driver gets the first bus that is added or returns to service.
- The Buses menu and the dashboard count approved drivers still waiting for a bus. Approving a driver again on the Drivers page, or adding one directly, warns the same way.

## Best stop order and portal sweep

- Drivers can choose **Find best order** on My route. TransitX arranges the stops into the shortest run from the driver's home to Air University (the exact best order for up to 12 stops), then plans the road route and times through them.
- Wording across the driver, admin and landing pages now matches the driver-led flow, and the README walkthrough follows it.

## Student home at signup

- Student signup has a map: students pin their home by clicking, dragging the pin or using their device's location. The pin must be within the service area, and only the student and the transport office see it.
- Approving a student puts them on the route of the stop nearest their home, among the routes in service, and sets that stop. The review panel shows the stop and how far it is before the office approves, and the welcome notice tells the student their route and stop. The office no longer chooses a route, except for older requests made before signup asked for a home.

## Admin review counts, view-only attendance and deletions

- The admin menu shows how many signups, routes, schedules and trips wait for review beside each link, like the notification count. The counts refresh every 45 seconds and straight after a decision, and the dashboard opens with a Waiting for review panel.
- Administrators view and export attendance but no longer change it. Only the trip's driver marks students Present or Absent.
- Students and drivers can be disapproved, approved again or deleted. Deleting a student removes their attendance records with the account. A driver who has run trips is kept for the attendance history, and a driver whose route has riders keeps it until the students move.
- Each driver is given a bus: the first free bus in service when their account is approved. Drivers who are disapproved or deleted give up their bus, and drivers still waiting get one as soon as a bus is free. The Drivers page shows each driver's bus and route and lets the office change the bus, and the Buses page shows each bus's driver. Buses cannot be deleted.
- The driver dashboard shows the driver's bus and route approval.

## Driver schedules and trips with office approval

- Drivers request their own schedules on a new Schedules page: a morning run from home to Air University or an evening run back home, a departure time and operating days. The arrival is worked out from the route plan. A request that was not approved can be changed and sent again, or withdrawn.
- Drivers request trips from their approved schedules for one day or a range of up to 31 days. Each trip uses the driver's assigned bus, and days that clash with another trip are skipped and listed. Drivers withdraw requests, cancel approved trips before they start, and only approved trips can start.
- The admin Schedules and Trips pages are now review lists, with waiting requests first and filters for approval. The office approves, disapproves with an optional reason, or deletes a request, and no longer creates, edits or cancels schedules and trips.
- Students and dashboards see only approved trips. Riders are told when a schedule or trip is approved and when an approved trip will not run.

## Driver routes with office approval

- Drivers now plan their own route. They name it, set their home on the map and add the stops between home and Air University. TransitX plans the road route from home through the stops to campus and works out every pickup time both ways.
- Drivers submit the route to the transport office, which approves or disapproves it with an optional reason. Only an approved route is in service and gives students their nearest stop. A driver can withdraw a waiting route, and editing an approved route takes it out of service until it is approved again.
- The admin Routes page lists every driver route with its driver, stops, riders and approval, opens a read-only map with the driver's home and timetable, and can approve, disapprove or delete a route. Administrators no longer create or edit routes or stops.
- Students see the road line from the driver's home but never a pin on it.

## Render deployment

- Added a `Dockerfile` and a Render Blueprint for a free Render web service, with a `/healthz` health check.
- On the deployed server, sign-in and form keys are kept in the database, so members stay signed in when the server restarts or a new version is deployed.
- Supabase's public root CA ships with the app, so a deployed server can verify the database's certificate.

## Illustrated avatars

- Members who would rather not upload a photo pick one of six illustrated avatars (four men and two women) or their initials on My profile. The choice shows in the header, the account menu and the profile card.
- A photo and an avatar replace each other, so each member has one picture at a time.

## Announcements and attendance export

- Administrators publish announcements to everyone, all students, all drivers or one route's riders and driver from the new Announcements page, and can delete them. Each announcement also arrives as a notification unless the member muted announcements.
- Students and drivers read the announcements meant for them on a new Announcements tab. The newest one from the last two weeks is featured on their dashboard.
- Administrators download every attendance mark between two dates as CSV from the attendance register, and students download their own history from My attendance. Cells that a spreadsheet would treat as formulas are written as text.

## Portal tabs, trips and riders

- Student and driver pages share a tab bar under the top bar: Overview, My route, Trips and Attendance for students; Overview, My route, Trips and Riders for drivers. On narrow screens it scrolls sideways with the current tab in view.
- Added a student Trips page with upcoming runs on the student's route, including the bus and driver, and the last 30 days of finished or cancelled trips with the student's own attendance mark.
- Added a driver Riders page that groups the students on the assigned route by boarding stop, with each stop's morning pickup time. It shows names, registration numbers and departments only, never home locations or contact details.
- Stop names in the route editor no longer truncate, and walking distances just under a kilometre read as 1.0 km.

## Route maps and calculated times

- Added Leaflet maps with OpenStreetMap tiles. Administrators, and drivers on their assigned route, add stops by clicking the map, drag pins to move them and reorder them in a list.
- TransitX plans the road route through every stop to Air University with OSRM and caches the result. If the server cannot reach OSRM, the editor's browser fetches the route and the server checks it before saving; if neither works, times are estimated from distance.
- Pickup times for every stop and schedule arrivals are calculated from the plan. Morning runs end at Air University; return runs start there and visit the stops in reverse.
- Schedules now have a direction, and administrators can assign each driver a route.
- Students pin their home on a new My route page or use their device's location. TransitX assigns the nearest stop and route, shows the walk, pickup and drop-off times, and keeps the home pin private.
- Added a timetable for each direction and notifications when a student's stop or a driver's route changes.
- The student dashboard shows a map of the student's route, home pin and stop.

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

## Account validation hardening

- Added shared validation for alphabetic names (minimum three letters), 11-digit phone numbers and strong passwords.
- Passwords now require at least 8 characters with uppercase, lowercase, a number and a special character across signup, account creation and password changes.
- Added matching HTML input hints and focused validation tests.
- Restricted local phone values to `03XXXXXXXXX`, student registration numbers to six digits, and semester values to 1–8.
- Added inline accessible validation messages, live regions, field descriptions and invalid-input styling across account forms.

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
