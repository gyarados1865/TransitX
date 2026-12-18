# TransitX database schema

The initial EF Core migration creates the Identity and transport tables in the `tracksure` PostgreSQL schema. The application accesses that schema through Npgsql. The migration history table is in the same schema.

| Entity | Relationship and integrity |
| --- | --- |
| ApplicationUser | Identity user with full name, phone, active status and a four-bit mask of muted notification kinds (trip, attendance, route and announcement). A check constraint keeps the mask between 0 and 15. |
| Student | One profile per user, unique registration number and one assigned route at a time. An optional private home pin (both coordinates or neither, in range) and an optional assigned stop, cleared if the stop is deleted. |
| Driver | One profile per user, unique license number and active status. An optional route assigned by the office, unique to that driver, which clears if the route is deleted. The `RemoveDriverHome` migration dropped the driver home pin. An optional bus, unique to that driver and restricted while assigned. |
| Bus | Unique registration number, positive capacity and an operational status. |
| Route | Parent for students, stops, schedules and trips. Planned by the office, which puts it in service by approving it: an approval of `Draft` (being planned), `Pending` (submitted by a driver before the office took over planning), `Approved` (in service) or `Rejected` (out of service), with an optional review note (up to 300 characters) and submission and review times. A check keeps a route in service only while it is approved. Caches the planned morning path as `[longitude, latitude]` pairs, the seconds and metres of each leg (stop to stop, then the last stop to campus), the planning source (`road` or `estimate`) and the time it was planned. Leg arrays are both present with equal, positive length, or both absent. |
| RouteStop | Belongs to a route and has a positive order unique within that route. An optional map position: both coordinates or neither, each in range. |
| Schedule | Belongs to a route and stores departure, arrival, a seven-bit operating-day mask with Monday in the lowest bit, and a direction: 0 for runs to campus, 1 for runs from campus. An approval of `Pending`, `Approved` or `Rejected` with the same review fields as a route; a check keeps it active only while approved. |
| Trip | References a bus, driver, route and optional schedule. An approval of `Pending`, `Approved` or `Rejected` with the same review fields as a route; a check lets only approved trips start or finish. PostgreSQL excludes overlapping scheduled or ongoing assignments for the same bus or driver, unless the trip was not approved. It also permits only one ongoing trip per bus or driver. |
| TripStudent | Captures eligible students when a driver starts a trip. The pair of trip and student identifies one roster entry. |
| Attendance | Links a boarding-list entry and marking user. A driver link is recorded for driver entries. A trip and student can have only one mark. |
| RegistrationRequest | One request per applicant Identity account. It records the requested portal, profile details, a student's optional home pin (both coordinates or neither, in range), submission time, and approval time and reviewer when approved. |
| ProfilePicture | At most one per user, deleted with the account. Stores the JPEG, PNG or WebP bytes, the detected content type and the upload time. |
| DataProtectionKey | ASP.NET Core Data Protection keys that protect sign-in cookies and form tokens. Used when `DataProtection:KeyStore` is `Database`, as in the container, so every restart and redeploy uses the same keys. Stored without encryption, so they are readable only to someone with database access. |
| AspNetUsers.AvatarKey | The illustrated avatar a member picked instead of a photo, or null for the initials badge. A check limits it to the six preset keys. Uploading a photo clears it, and picking an avatar deletes the photo, so a member has one picture at a time. |
| Notification | Belongs to one user and is deleted with the account. Stores the kind, title, body, an optional portal link, the creation time and the read time. Check constraints limit the kind to account, trip, attendance, route, announcement or security, and the link to a local path that cannot leave the site. Indexes serve the newest-first inbox and the unread count. |
| Announcement | A title (up to 120 characters) and message (up to 1,000) for everyone, all students, all drivers or one route. A check requires a route exactly when the audience is one route, and non-blank text. Deleted with its route; the author link clears if the administrator account is removed. Indexed newest first. |

Historical trip and attendance references require restrictive deletes. Accounts and transport records with history can be deactivated.

Trip times use local service dates. An arrival earlier than its departure time falls on the following date. Assignment intervals include the departure instant and exclude the arrival instant so consecutive trips can share a boundary.

The boarding-list migration preserves entries for all previously marked students. For trips already in progress when the migration runs, it also includes students actively assigned to the route at migration time.

Coordinate checks are written so they never evaluate to NULL, because PostgreSQL accepts a row whose check is NULL. Route timing is recalculated whenever a stop changes, inside the same transaction and under the route lock. Morning runs visit the stops in order and end at campus; return runs start at campus and visit them in reverse. Each intermediate stop adds the configured dwell time. Schedule arrivals follow the plan once every stop is placed.

Notifications are written in the same transaction as the change they describe, so a failed or rolled-back change leaves no notice. Muted kinds are skipped when the notification is created; account and security notices cannot be muted.

Signup creates an inactive Identity account and a pending request in one transaction. Approval writes the correct profile and role, activates the account and records the reviewer in a single transaction. Declining removes the pending request and its inactive account.

The `DriverOwnedApprovals` migration marks every route, schedule and trip that existed before approvals as approved, except routes and schedules that were already out of service, which become not approved. It keeps one driver on any route that several drivers shared, and gives each active driver a bus: the one they drove most recently if it is free, otherwise the first free active bus.
