# TrackSure AU database schema

The initial EF Core migration creates the Identity and transport tables in the `tracksure` PostgreSQL schema. The application accesses that schema through Npgsql. The migration history table is in the same schema.

| Entity | Relationship and integrity |
| --- | --- |
| ApplicationUser | Identity user with full name, phone and active status. |
| Student | One profile per user, unique registration number and one assigned route at a time. |
| Driver | One profile per user, unique license number and active status. |
| Bus | Unique registration number, positive capacity and an operational status. |
| Route | Parent for students, stops, schedules and trips. |
| RouteStop | Belongs to a route and has a positive order unique within that route. |
| Schedule | Belongs to a route and stores departure, arrival and a seven-bit operating-day mask with Monday in the lowest bit. |
| Trip | References a bus, driver, route and optional schedule. Route, bus and driver timelines are indexed by trip date. Trip overlap enforcement is planned for milestone 8. |
| Attendance | Links a trip, student and marking user. A driver link is recorded for driver entries. The trip and student pair is unique. |

Historical trip and attendance references require restrictive deletes. Accounts and transport records with history can be deactivated.
