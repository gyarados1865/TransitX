# TransitX progress

## Milestone 1 complete

- Read the full semester scope. The workspace began with the scope document and no Git repository.
- Verified SDK 9.0.319, Visual Studio 2022 Enterprise 17.14 with ASP.NET and web development tools, Git 2.55.0.windows.3 and GitHub CLI 2.108.0. GitHub CLI is already on the machine PATH.
- Initialized `main` and created the solution and Blazor Interactive Server web project.
- Built the Release solution with zero compiler warnings or errors. The HTTP smoke test passed for the home page, Interactive Server marker, Blazor client script and SignalR negotiation. The HTTP-only smoke run logged the expected message about the absence of an HTTPS port. The foundation has no automated test project yet.
- Built the Release solution with Visual Studio 2022 MSBuild. Verified the private GitHub repository's `main` matches the foundation commit `d5084b6165a8502ebbcefde9e3febe0f7ea04b1e`.

## Milestone 2 complete

- Created the dedicated `tracksure-au` Supabase project in Mumbai. Configured User Secrets to connect to its session pooler using the Supabase CA and full TLS verification.
- Generated and applied `20261217143327_InitialDatabase` against the live development database. The EF model matches the migration snapshot.
- Built the Release solution with zero compiler warnings or errors and passed both hosted integration tests. They verified bus CRUD and PostgreSQL rejection of nonpositive bus capacity.

## Milestone 3 complete

- Added ASP.NET Core Identity sign-in, antiforgery-protected sign-out, role-specific routing, local first-administrator setup and administrator-only account provisioning.
- Verified all eight tests against the dedicated Supabase project. The checks cover anonymous challenges, valid and invalid sign-in, inactive accounts, denied cross-role access, sign-out, protected provisioning and PostgreSQL CRUD and integrity.
- The project has no permanent administrator yet. The documented setup prompts for the administrator's own credentials locally.

## Milestone 4 complete

- Added the responsive role-aware portal layout, local Bootstrap assets, reusable components and database-driven administrator overview.
- Verified that creating a driver changes the live dashboard count. Reviewed the authenticated dashboard in Edge at 1280 and 390 pixels. At both widths the page fit the viewport and the interactive account form switched between Student and Driver fields.

## Milestone 5 complete

- Added the administrator student directory with search, department and route filters, pagination, profile editing and account deactivation and reactivation.
- Verified the Release build and all ten tests against Supabase. Student tests covered linked account creation, duplicate rejection, contact validation, route changes, access changes and anonymous denial.

## Milestone 6 complete

- Added driver directory management, driver account links, the fleet register and recent bus assignment review.
- Verified the Release build and 13 tests against Supabase. Fleet tests covered driver and bus creation, uniqueness, capacity, driver profile changes and protection of scheduled assignments during deactivation.

## Milestone 7 complete

- Added route management, stop editing and reordering, and schedules with selected operating days and overnight arrivals.
- Verified the Release build and 16 tests against Supabase. Covered stop ordering, duplicate positions, stop removal, schedule validation and route deactivation.

## Milestone 8 complete

- Added administrator trip assignments and history, cancellation and driver-only start and completion.
- Applied the PostgreSQL trip assignment migration. The database rejects overlapping scheduled or ongoing assignments and simultaneous starts for the same bus or driver.
- Verified the Release build and 19 tests against Supabase, including concurrent assignments, overnight overlap, adjacent time intervals and driver ownership.

## Milestone 9 complete

- Added manual Present and Absent attendance, route-based boarding previews, stored trip rosters, administrator correction, and personal student history and statistics.
- Applied the boarding-list migration. It preserves recorded attendance and limits new marks to the trip roster.
- Verified the Release build and 24 tests against Supabase. Covered driver ownership, ineligible students, repeated submissions, route changes after a trip starts, stale edits and student privacy.

## Milestone 10 complete

- Completed the driver and student dashboards with role-specific transport assignments, trip status, personal profile data, route stops, schedules and attendance summaries.
- Configured university service times to use Asia/Karachi. Verified the Release build and all 25 tests against Supabase, including dashboard isolation between roles.

## Milestone 11 complete

- Passed the Release build with zero warnings and errors, all 27 tests, and the EF migration model check.
- Ran the application over HTTPS in Edge. Verified administrator edits to buses, stops, schedules, students and drivers, driver trip start and completion, manual attendance, student attendance visibility and access denial. Reviewed dashboard layouts at 1280 and 390 pixels.
- Refined HTTPS launch settings, sign-in feedback during a database outage, optional phone validation, table layout and recent trip visibility after early completion.

## Milestone 12 delivery

- Documented Visual Studio setup, database migrations, local administrator provisioning, the three-role demonstration and the regression commands.
- Recorded the delivery scope and milestone history in the [completion report](COMPLETION_REPORT.md).

## Portal redesign

- Added separate public entry points that open the correct dashboard after role-specific sign-in.
- Added account access guidance and redesigned the public pages, administrative workspace, and driver and student portals using the supplied Material You reference.
- Verified the Release build with zero warnings and errors and all 30 tests against the development test configuration. Checked portal navigation, sign-in, account help, image loading and viewport fit in Edge at 1280 and 390 pixels.
- The [campus shuttle photograph](src/TransitX/wwwroot/images/campus-shuttle.jpg) was created with built-in ImageGen.

> Photorealistic editorial photograph for a university transport portal, landscape 3:2. A modern clean white campus shuttle bus with a subtle deep teal lower stripe, seen three-quarter front, parked along the curb in front of a contemporary South Asian university building and landscaped trees. Calm warm morning sunlight, natural color, architectural magazine quality, realistic details. Bus centered slightly right, keep subject visible in a near-square crop. No text, lettering, logos, readable plates, graphics or watermark.

## Portal signup and approvals

- Added public Student and Driver signup at `/signup/student` and `/signup/driver`. Students provide a registration number, department and semester. Drivers provide a license number. Applicants choose and confirm their own password.
- Signup creates an inactive Identity account and a pending request in one transaction. The account has no role or profile until approval. A duplicate email receives the same response as a new application. Signup submissions are rate limited per client address.
- Added the administrator **Signup requests** queue at `/admin/registrations`. Approval assigns the role, creates the Driver or Student profile, activates the account and records the reviewer in one transaction. Student approval requires an active route. Declining removes the pending account so the applicant can apply again. A row lock lets only one of two concurrent reviews succeed.
- Applied `20261217212447_AddRegistrationRequests` to the development database. EF Core reports no pending model changes.
- Verified the Release build with zero warnings and errors and all 34 tests against Supabase. The new tests cover role-specific signup fields, refused sign-in while pending, concurrent double approval, route-required Student approval, decline and reapplication, Driver approval, role redirects and administrator-only queue access.
- Checked both signup forms in the browser at 1280 and 375 pixels. Each showed only its own profile fields, neither overflowed horizontally, and Identity password-policy errors appeared on the form without echoing the password.

## Interface cleanup

- Removed the **Transport accounts** page and every link to it. `AccountProvisioning.CreateAsync` remains as an administrator-only server operation that the integration tests use to seed accounts.
- Removed the bare `/signup` chooser. `/signup/student` and `/signup/driver` remain, and any other slug redirects to the portal list.
- Removed duplicate public links. The header keeps **Account help** and one **Get started** button, the hero keeps one portal button, and each sign-in page shows only its own signup link.
- Verified the Release build with zero warnings and errors and all 36 tests against Supabase. New tests confirm that `/signup` and `/admin/accounts` return 404 and that each public link appears once.

## Logo and themes

- Added the TransitX logo as an inline SVG component (`BrandLogo`) and as `favicon.svg`. It shows a dotted route from a start point to a location pin with a check mark.
- Added light and dark themes. `js/theme.js` toggles Bootstrap's `data-bs-theme` and stores the choice in the `tx-theme` cookie. `App.razor` renders the saved theme on the server so it holds across enhanced navigation without a flash. The stylesheets now use shared colour tokens instead of fixed colours.
- Verified the Release build with zero warnings and errors and all 42 tests against Supabase. New tests cover server rendering of the saved theme, rejection of unknown cookie values, and the logo, toggle and favicon markup. Checked the home, sign-in and student pages in both themes at 1280 pixels and the student dashboard at 375 pixels without horizontal overflow.

## Profile settings

- Added `/profile` for Admin, Driver and Student accounts. `ProfileService` takes the account only from the verified sign-in and checks its security stamp and active status. A details or password change reissues the sign-in cookie, so the header name updates and the session survives the stamp rotation.
- Profile pictures are stored in `ProfilePictures` (one row per user, removed with the account). Database checks limit the type to JPEG, PNG or WebP and the size to 1 MB. Uploads are checked by file signature, not by the declared type, and require an antiforgery token. `/account/avatar` serves the picture, or an initials badge, with an ETag, `nosniff` and a sandboxing content policy.
- Verified the Release build with zero warnings and errors and all 55 tests against Supabase. New tests cover anonymous access, signature checks, oversize and unsupported uploads, ETag revalidation, picture removal, details saving and password change.

## Rename to TransitX

- Renamed the product to TransitX. The solution is now `TransitX.sln` with projects `src/TransitX` and `tests/TransitX.Tests`, and the namespaces match. The new logo shows two crossing routes in amber and white.
- Moved development secrets to the `TransitX.Development` User Secrets ID under the key `ConnectionStrings:TransitX`. The previous secrets folder was left in place.
- The PostgreSQL schema keeps its internal name `tracksure` so the existing migrations and data stay valid. The Supabase project and the GitHub repository keep their existing names.
- The product is a browser application only. The documentation now describes narrow-window layouts as browser layouts.
- Verified the Release build with zero warnings and errors and all 55 tests against Supabase.

## Interface redesign

- Restyled the site after the "Vehicle Transport Service Website Landing Page" reference: off-white paper, near-black ink, amber actions, blue section markers, heavy headings and rounded photo cards. Dark mode uses the same amber accent on a near-black surface.
- The landing page now has a photo hero with a faded "On time" headline, an about collage, a dark how-it-works band, feature tiles, photo portal cards and a join banner. Sign-in, signup and dashboard headers use role-specific photos.
- `js/site.js` adds scroll reveals, closes menus on an outside click or Escape, asks for confirmation before signing out, toggles password visibility and collapses the portal menu on narrow windows. Content stays visible without JavaScript and with reduced motion.
- The portal shell has a dark icon sidebar and a top bar with the theme toggle and an account menu showing the picture, name, email and role. The password change moved from My profile to the new Settings page, which also offers Light, Dark and Match device themes.
- Verified the Release build with zero warnings and all 59 tests against Supabase. Checked the landing page in both themes at 1280 pixels, the sign-in eye toggle, the account menu, the sign-out confirmation and its cancel action, Settings, My profile, and the dashboard and landing page at 375 pixels without horizontal overflow.

## Notifications

- Added the `Notifications` table and the `MutedNotifications` account column with the `AddNotifications` migration, applied to the Supabase development database. Notifications are created inside the transaction of the change they report.
- Administrators hear about new signups; new members about approval; drivers about assigned, changed and cancelled trips; route students about new, changed, started, completed and cancelled trips; students about each attendance mark; and every member about a password change.
- The top bar shows a bell with the unread count and the latest five notices. Opening a notice marks it read and follows its portal link. `/notifications` lists all notices with All and Unread filters, Mark all as read and Clear read with a confirmation. The badge refreshes every 45 seconds while the tab is visible.
- Settings has switches for trip, attendance, route and announcement notices. Account and security notices always arrive.
- Every read and update is limited to the signed-in account and checks its security stamp. Links are restricted to local portal paths by the service and by a database constraint.
- Verified the Release build with zero warnings and all 67 tests against Supabase. In the browser, opened the bell, followed a notice to the attendance page, marked all read, saved and restored a muted kind, and checked the dropdown at 375 pixels.

## Route maps and calculated times

- Vendored Leaflet 1.9.4 after matching the npm tarball's SHA-512 and the published SHA-256 hashes of `leaflet.js` and `leaflet.css`. The map script loads Leaflet only on map pages, with an integrity check. Tiles come from OpenStreetMap with attribution and a dark-mode filter.
- The `AddRouteMaps` migration adds stop coordinates, cached route plans, schedule direction, student home pins and assigned stops, and driver route assignments, with range and pairing checks. It was applied to the Supabase development database.
- `RouteMapService` lets administrators edit any route and drivers edit only their assigned route. Each change plans the morning path through the stops to Air University (33.713944 N, 73.025864 E, from OpenStreetMap) and updates schedule arrivals. OSRM car times are scaled by 1.25 for a bus. Without OSRM, the estimate uses straight-line distance × 1.35 at 24 km/h. Each intermediate stop adds 60 seconds.
- Students set a private home pin within 60 km of campus. Saving it assigns the nearest placed stop on any active route. When a route's stops change, only students on that route are reassigned, so editing one route never moves riders off another.
- The public OSRM servers accept only TLS 1.3, which the Windows 10 TLS stack used by .NET cannot negotiate, so road routing failed on this laptop. The editor now asks the browser for the route in that case. The server accepts the browser's answer only if it matches the current stops, has one leg per stop, road distances between 0.5 and 5 times the straight line, bus speeds between 0.8 and 40 m/s, and a line that stays within 90 km of campus. Verified in the browser: Ahmed's two stops follow the roads (10.1 km, 20 minutes; morning 07:15 → 07:26 → 07:35, return 14:30 → 14:38 → 14:50), and Ali's home pin assigned F-10 Markaz.
- The student dashboard has a compact route map. The editor's stop list puts its buttons on a second row, so long names fit beside the map.
- Fixed a test that tracked entities its cleanup deleted directly, and removed the test routes and accounts that its failed cleanup had left in the development database.

## Portal tabs, trips and riders

- `RoleTabs` renders in the portal layout for student and driver pages only, so shared pages such as the profile have no tabs. `site.js` scrolls the active tab into view on narrow screens.
- `RoleDashboardService.GetStudentTripsAsync` lists up to 20 upcoming and 20 recent trips on the student's route, joined to the student's own attendance. `GetDriverRidersAsync` lists active students on the driver's assigned route with their stop.
- Tests cover role checks, the attendance join, rider grouping, the tab markup on student pages and its absence on the profile page, and anonymous redirects for the new pages.
- Demo data in the development database: bus TX-101 with an upcoming trip on Mon 21 Dec and a completed trip on Thu 17 Dec on Main Campus Shuttle (Ali marked Present), and Ahmed assigned to the route with stops F-10 Markaz and F-8 Markaz.

## Announcements and attendance export

- The `AddAnnouncements` migration adds the `Announcements` table with audience, route and text checks. It was applied to the development database, and the model check reports no pending changes.
- `AnnouncementService` publishes an announcement and its notifications in one transaction. Students see announcements for everyone, for students and for their route. Drivers see those for everyone, for drivers and for their assigned route.
- `AttendanceExport` writes RFC 4180 CSV with a UTF-8 byte order mark. Values starting with `=`, `+`, `-`, `@`, tab or carriage return get a leading apostrophe. The administrator export covers up to 366 days and 50,000 rows. Both endpoints check the request's user with the same security stamp, role and active-account test as the portal pages, through a new `PortalAccess` overload that takes the user from the request.
- Tests sign in a temporary administrator over HTTP to render the announcement and attendance pages and download a real CSV. They also cover audience filtering for each role, route-scoped notifications, validation, deletion, CSV quoting and anonymous redirects. Broadcast audiences are tested with directly inserted rows, so the suite never notifies real members.
- Demo data: one announcement on Main Campus Shuttle, which notified Ali and Ahmed.

## Illustrated avatars

- The `AddAvatarPresets` migration adds a nullable `AvatarKey` to `AspNetUsers`, checked against the six preset keys. The constraint is generated from the avatar catalog, so adding an avatar shows up as a pending model change. It was applied to the development database, and the model check reports no pending changes.
- `/account/avatar` serves the photo first, then the chosen avatar, then the initials badge, each with its own ETag. Picking an avatar posts to `/account/avatar/preset` with an antiforgery token. Unknown keys are rejected.
- The avatars are original SVG drawings with a title for screen readers. They wrap as four and three in a narrow panel and sit in one row when there is room. Checked at 1280 and 375 pixels as Ahmed, who was then switched back to his initials.

## Render deployment

- Azure for Students could not be activated, so TransitX deploys to Render from the `Dockerfile` and `render.yaml` Blueprint.
- The `AddDataProtectionKeys` migration adds the `DataProtectionKeys` table, and the keys are stored there under the application name `TransitX` when `DataProtection:KeyStore` is `Database`, which the Dockerfile sets. Local runs keep the machine's key store, so the sign-in page still reports an unavailable database instead of failing. It was applied to the development database, and the model check reports no pending changes. A test confirms the stored keys are not DPAPI-encrypted, which a Linux host could not read.
- The published app was run locally in Production with the connection string from an environment variable, the bundled CA and forwarded headers. The health check, pages, static assets and HTTPS-aware redirects worked. Ahmed signed in and opened the route map, and he was still signed in after the server restarted.
- Ali's account is deactivated in the development database, so his sign-in is refused. It was deactivated outside this work and left unchanged.
- Docker is not installed on the development machine, so the container itself is first built by Render.
- Deployed through the TransitX Blueprint to the Render web service `transitx`, live at https://transitx-xhcr.onrender.com. The first build from `c4e5c72` succeeded. On the live site the health check answers, HTTP redirects to HTTPS, HSTS is sent, pages and assets load, portal redirects keep HTTPS, the login form renders with keys from the database, and a sign-in for an unknown account reaches the database and is refused normally.

## Driver routes with office approval

- Requirements update: drivers create routes, schedules and trips; the office approves, disapproves, deletes and monitors; students give their home at signup. Delivered in parts, each tested and pushed on its own.
- The `DriverOwnedApprovals` migration adds approvals to routes, schedules and trips, a home pin and a unique bus to drivers, a home pin to signup requests, and limits each route to one driver. Existing records stay approved. Ahmed kept bus TX-101 and Hamza received the other free bus. It was applied to the development database, and the model check reports no pending changes.
- Rejected trips no longer hold their bus and driver for that time, and only approved trips can start.
- Route plans start at the driver's home when it is set: one extra leg, stop times after leaving home, and evening runs that end at home. Students on a route that is being changed keep it, and approval gives them their nearest stops again.
- Tests cover the full driver route workflow, office decisions and notifications, the home start in timetables and browser road plans, riders not seeing the home pin, and the admin Routes page over HTTP. All 105 tests pass. Ahmed's approved route was checked in the browser.

## Driver schedules and trips with office approval

- `ScheduleManagement` and `TripManagement` now take requests only from drivers, for their own approved route and assigned bus, and give the office approve, disapprove and delete. Trip requests for a date range use a savepoint per day, so a clash skips that day and keeps the rest.
- Retiring a bus or a driver now ignores trips that were not approved.
- The driver portal has a Schedules page and a Trips page with the request form. The admin Schedules and Trips pages lost their create and edit forms, and the attendance register lists approved trips only.
- Tests cover the full schedule and trip workflow for two drivers (requests, duplicates, ownership, approval, disapproval with a note, resubmission, withdrawal, cancellation, running only approved trips, deletion limits and two requests at once), trip approval notices, and the admin Schedules and Trips pages over HTTP. All 106 tests pass. The driver Schedules and Trips pages were checked in the browser as Ahmed.

## Admin review counts, view-only attendance and deletions

- `ReviewQueue` counts waiting signups, routes, schedules and trips for an active administrator. The layout shows them beside the admin menu links, the notification summary endpoint returns them for `site.js` to refresh, and review pages refresh them after each decision.
- `AttendanceService.SaveAsync` accepts only the trip's driver, and the office's boarding list is read-only.
- `BusAssignment` gives a driver the first free bus in service (with `FOR UPDATE SKIP LOCKED`, so simultaneous approvals take different buses), passes freed buses to waiting drivers, and releases a bus that leaves service. It runs on signup approval, account creation, bus changes, disapproval, approval again and deletion.
- `DriverManagement.DeleteAsync` and `StudentManagement.DeleteAsync` delete accounts that have no history to keep, as described in the changelog.
- One run of the new deletion test failed during cleanup and left a test bus, a test driver, a test route and its temporary administrator in the development database. The test now clears its tracked rows before cleanup, and the leftovers were removed. The database again holds only the two real buses, held by Ahmed and Hamza.
- All 107 tests pass. Ahmed's dashboard shows his bus and approved route in the browser.

## Student home at signup

- `Signup.razor` stays a plain server-rendered form. `site.js` finds the `[data-home-picker]` map, also after enhanced navigation, and loads `route-map.js`, whose new `picker` export places the pin and writes it to hidden `Input.HomeLatitude` and `Input.HomeLongitude` fields. The server checks the pin again with the same service-area rule as the route maps.
- `RegistrationService` stores the pin on the request, previews the nearest stop for the office, and on approval assigns the student's route, stop and home from the nearest placed stop on any route in service.
- The signup test now covers a missing pin, a pin outside the service area, the stored pin, the stop preview, approval onto the nearest stop's route, and the welcome notice. All 107 tests pass. In the browser, the signup map loaded on campus, a click placed the pin and filled the hidden fields, and the map started again after switching between the Student and Driver signup pages. No signup was submitted on the shared database.

## Best stop order and portal sweep

- `StopOrdering` finds the shortest straight-line order from the driver's home through the stops to campus: Held-Karp for up to 12 stops, and nearest-neighbour improved by 2-opt above that. `RouteMapService.ArrangeStopsAsync` renumbers the stops and plans the route again.
- Updated pages that still said the office assigns routes and buses, the landing page steps, the README walkthrough and the completion report.
- New tests: the ordering against every permutation of seven stops, stops along a line, large random routes, the driver action on a real route plan, and every admin page loading without an error. All 116 tests pass.

## Bus warning

- `RegistrationService.ApproveAsync` now returns an `ApprovalResult` with a warning when no bus was free, and `BusAssignment.WarnNoBusAsync` notifies every administrator. Driver re-approval and accounts the office creates warn the same way. A unique index on `Drivers.BusId` and the `SKIP LOCKED` assignment already keep one bus to one driver.
- `ReviewCounts` gains `DriversWithoutBus`, shown on the Buses menu, the summary endpoint and the dashboard.
- The signup test approves a driver while the only free bus is out of service, checks the warning and the notification, then returns the bus to service and checks the driver receives it. The test now also removes the admin notifications its applicants created.

## Office plans routes

- `RouteMapService` edits are for administrators only. `CreateRouteAsync`, `UpdateRouteAsync` and `ListDriverChoicesAsync` create routes and assign drivers, and `AssignDriverAsync` keeps one route per driver and notifies both drivers. Driver home, submit and reopen methods are gone, and road plans run from the first stop to campus.
- `StopOrdering.Shortest` takes an optional start. Without one, the exact search lets the run begin at any stop, and the greedy pass begins at the stop farthest from campus.
- `RouteStopEditor` is the office's planner, with route details, driver choice and put-in-service or take-out-of-service actions. With those tools hidden, it is also the driver's read-only My route page. The separate admin `RouteReview` view is removed. `RouteManagement.ApproveAsync` puts any planned route in service.
- The `RemoveDriverHome` migration drops `Drivers.HomeLatitude`, `Drivers.HomeLongitude` and their check. It is applied after the new code is live, because the code it replaces still reads the columns.
- The route workflow, map and admin page tests now cover the office creating, editing, ordering and assigning routes, and drivers, other drivers and students being refused edits. The ordering tests cover runs without a start. All 121 tests passed. In the browser, Ahmed's My route showed his route read-only, with no home pin and no console errors.

## Place search on the stop map

- `NominatimPlaceSearch` (behind `IPlaceSearch`) asks OpenStreetMap's Nominatim, the provider the maps and road routes already use, for places inside the service-area box and for the address of a clicked point. Requests run at most once a second, are cached and are never sent as someone types. When Nominatim fails, the office is told to click the map instead. `PlaceFinder` allows only administrators, so the app cannot be used as an open geocoding proxy. `Routing:GeocoderUrl` sets the server, and leaving it empty turns search off.
- `RouteStopEditor` gains the search form and result list, moves the map to the chosen place, and pre-fills new stops from search results or from the clicked point's address. The Routes page opens the editor from `?route=`.
- New tests cover parsing, the service-area filter, duplicate results, caching, failure, the off switch, query checks and admin-only access, plus the editor link rendering the search. A one-off run against the live Nominatim found F-10 Markaz with its address and named a clicked point on Jinnah Avenue. That check is not kept as a test, because tests never call outside services.

## Fixed university hours, assigned by the office

- `UniversityHours` times a run from the route's cached legs. The morning start is `MorningArrival` minus the rounded run minutes, and the evening start is `EveningDeparture`. `Problem` refuses a run outside `EarliestPickup` and `LatestDropOff`. `CampusOptions` holds the four times (9:00 AM, 4:00 PM, 6:00 AM and 7:00 PM by default).
- `ScheduleManagement.AddAsync` lets the office add schedules. They are approved at once, with one run per direction per day. `ApproveAsync` and `DisapproveAsync` put a schedule back in service or take it out. The driver request and withdraw methods are gone. `TripManagement.AssignAsync` assigns morning, evening or both runs to the route's driver and bus. `GetAssignOptionsAsync` feeds the admin form. The driver request, options and withdraw methods are gone.
- `RouteMapService.RetimeAsync` runs whenever a route is replanned. It moves schedules and not-yet-started trips to the hours and tells riders. `RefreshAsync` notifies the office when a route first stops fitting the hours. `RouteMapData` exposes the morning and evening runs and the hours problems, and `MapStop.EveningTime` holds each drop-off.
- OSRM has no live traffic, so times use its road durations multiplied by `BusTimeFactor`. The editor says so.
- `TripTests` now covers the office flow: the times, refusals, out-of-service and back, assigning both runs with clashes skipped, retiming, the too-long route and the race. The route map, notification and admin page tests follow the new times and pages, and all 125 tests passed. A one-off run retimed Main Campus Shuttle to 8:40 to 9:00 AM and 4:00 to 4:20 PM. In the browser, Ahmed's Schedules, My route and Trips pages showed those times read-only.

## 12-hour times and walkthrough

- `TimeText.Of` formats times as `h:mm tt` in the invariant culture. It replaces every `HH:mm` in components, service messages and the attendance export, and announcement times use `h:mm tt`. `TransitX.Services` is now imported for all components.
- `UniversityHoursTests` covers the 12-hour format (midnight, noon, afternoon), both run directions, the three-hour limits and configured hours. The dashboard export test expects `8:00 AM`. All 132 tests passed. In the browser, the driver's timetable showed 8:40 AM to 9:00 AM and 4:00 PM to 4:20 PM.
- The README walkthrough and the completion report describe the office-planned flow, place search and the fixed hours.

## Account input validation hardening

- Added shared server-side validation attributes for names, phone numbers and passwords.
- Names now require at least three alphabetic characters and may contain spaces only; digits, dashes and punctuation are rejected.
- Optional phone values must be exactly 11 ASCII digits when supplied. The signup, profile and administrator forms now expose numeric length and pattern hints.
- New and changed passwords now require at least 8 characters, uppercase, lowercase, a number and a special character. ASP.NET Core Identity and the view models enforce the same policy.
- Updated administrator setup, public signup, profile editing and account-management validation paths, plus focused validation tests.
- Release build passed with zero warnings/errors; focused validation tests passed (17), and the full suite passed with 127 passed and 22 environment-dependent database tests skipped.
- Follow-up hardening now requires Pakistani local phone values in `03XXXXXXXXX` format, six-digit student registration numbers, and semesters from 1 through 8.
- Added inline `ValidationMessage` feedback with live regions, field descriptions and invalid-field styling across signup, login, profile, password, student and driver forms.
- The focused validation suite now has 26 passing tests; the full suite has 136 passed and 22 environment-dependent database tests skipped.

