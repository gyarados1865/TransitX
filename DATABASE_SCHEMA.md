# TrackSure AU database schema

The initial migration is planned for milestone 2. This outline describes the scope requirements.

| Entity | Relationship and integrity |
| --- | --- |
| ApplicationUser | Identity user with full name, phone and active status. |
| Student | One profile per user, unique registration number and one assigned route at a time. |
| Driver | One profile per user, unique license number and active status. |
| Bus | Unique registration number, positive capacity and an operational status. |
| Route | Parent for students, stops, schedules and trips. |
| RouteStop | Belongs to a route and has a positive order unique within that route. |
| Schedule | Belongs to a route and stores departure, arrival and operating days. |
| Trip | References a bus, driver, route and optional schedule. Active assignments for a bus or driver must not overlap. |
| Attendance | Links a trip, student and marking driver. The trip and student pair is unique. |

Historical trip and attendance references require restrictive deletes. Accounts and transport records with history can be deactivated.
