# TransitX database schema

The initial EF Core migration creates the Identity and transport tables in the `tracksure` PostgreSQL schema. The application accesses that schema through Npgsql. The migration history table is in the same schema.

| Entity | Relationship and integrity |
| --- | --- |
| ApplicationUser | Identity user with full name, phone, active status and a four-bit mask of muted notification kinds (trip, attendance, route and announcement). A check constraint keeps the mask between 0 and 15. |
| Student | One profile per user, unique registration number and one assigned route at a time. |
| Driver | One profile per user, unique license number and active status. |
| Bus | Unique registration number, positive capacity and an operational status. |
| Route | Parent for students, stops, schedules and trips. |
| RouteStop | Belongs to a route and has a positive order unique within that route. |
| Schedule | Belongs to a route and stores departure, arrival and a seven-bit operating-day mask with Monday in the lowest bit. |
| Trip | References a bus, driver, route and optional schedule. PostgreSQL excludes overlapping scheduled or ongoing assignments for the same bus or driver. It also permits only one ongoing trip per bus or driver. |
| TripStudent | Captures eligible students when a driver starts a trip. The pair of trip and student identifies one roster entry. |
| Attendance | Links a boarding-list entry and marking user. A driver link is recorded for driver entries. A trip and student can have only one mark. |
| RegistrationRequest | One request per applicant Identity account. It records the requested portal, profile details, submission time, and approval time and reviewer when approved. |
| ProfilePicture | At most one per user, deleted with the account. Stores the JPEG, PNG or WebP bytes, the detected content type and the upload time. |
| Notification | Belongs to one user and is deleted with the account. Stores the kind, title, body, an optional portal link, the creation time and the read time. Check constraints limit the kind to account, trip, attendance, route, announcement or security, and the link to a local path that cannot leave the site. Indexes serve the newest-first inbox and the unread count. |

Historical trip and attendance references require restrictive deletes. Accounts and transport records with history can be deactivated.

Trip times use local service dates. An arrival earlier than its departure time falls on the following date. Assignment intervals include the departure instant and exclude the arrival instant so consecutive trips can share a boundary.

The boarding-list migration preserves entries for all previously marked students. For trips already in progress when the migration runs, it also includes students actively assigned to the route at migration time.

Notifications are written in the same transaction as the change they describe, so a failed or rolled-back change leaves no notice. Muted kinds are skipped when the notification is created; account and security notices cannot be muted.

Signup creates an inactive Identity account and a pending request in one transaction. Approval writes the correct profile and role, activates the account and records the reviewer in a single transaction. Declining removes the pending request and its inactive account.
