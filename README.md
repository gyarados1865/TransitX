# TransitX

TransitX is a university transport portal for the Visual Programming semester project. It uses Blazor Interactive Server, Bootstrap, ASP.NET Core Identity, and EF Core with Npgsql. Data lives in the dedicated Supabase PostgreSQL project.

## Visual Studio 2022 setup

Use Visual Studio 2022 17.14 with the **ASP.NET and web development** workload and the .NET 9 SDK. The project targets .NET 9 for compatibility with the semester environment. Microsoft has ended support for .NET 9. [Microsoft .NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy)

1. Open `TransitX.sln` and set **TransitX** as the startup project.
2. Configure the development database, apply migrations, and provision the administrator as described below.
3. Select the **https** launch profile and press **F5**. The application opens at [https://localhost:7018](https://localhost:7018).

From PowerShell in the repository directory, the equivalent launch commands are:

```powershell
dotnet build TransitX.sln
dotnet run --project src/TransitX --launch-profile https
```

If the browser cannot verify the local HTTPS certificate, check it with `dotnet dev-certs https --check --trust`. Use `dotnet dev-certs https --trust` to install trust when needed.

## Configure and migrate the database

The development machine is configured for the dedicated `tracksure-au` Supabase project. On another machine, open **Connect** in that project and choose **Session pooler** for an IPv4-only network. Download the PostgreSQL CA from Supabase **Database Settings**. [Supabase PostgreSQL connection guide](https://supabase.com/docs/guides/database/connecting-to-postgres)

Right-click **TransitX** in Visual Studio and select **Manage User Secrets**. Add the Npgsql connection string using the project's host, username, database password and local certificate path. The example uses forward slashes so the Windows path fits JSON syntax.

```json
{
  "ConnectionStrings:TransitX": "Host=POOLER_HOST;Port=5432;Database=postgres;Username=postgres.PROJECT_REF;Password=DATABASE_PASSWORD;SSL Mode=VerifyFull;Root Certificate=C:/path/to/supabase-ca.crt;Maximum Pool Size=10"
}
```

For deployment, supply the equivalent setting through `ConnectionStrings__TransitX` and make the CA readable at the specified path. Set `Transport__TimeZone` to override the default university time zone, `Asia/Karachi`.

Run the migrations from the solution directory. PostgreSQL creates the application tables in the `tracksure` schema and uses the `btree_gist` extension to enforce non-overlapping assignments. [Database schema](DATABASE_SCHEMA.md)

```powershell
dotnet tool restore
dotnet ef database update --project src/TransitX -- --environment Development
dotnet ef migrations list --project src/TransitX -- --environment Development
```

## Provision the first administrator

After applying migrations, run this once from an interactive PowerShell window in the repository directory.

```powershell
dotnet run --project src/TransitX --launch-profile https -- --provision-admin
```

Enter your name, email, and a password with at least 12 characters, including uppercase, lowercase, a digit, and a symbol. Password input is hidden. Setup hashes the password with Identity and creates the first administrator and the three roles in one transaction.

## Demonstrate the application

The landing page links to separate sign-ins for [Students](https://localhost:7018/login/student), [Drivers](https://localhost:7018/login/driver), and [Administrators](https://localhost:7018/login/admin). A successful role-specific sign-in opens that role's dashboard directly. New users can choose [Student signup](https://localhost:7018/signup/student) or [Driver signup](https://localhost:7018/signup/driver) and choose their own password.

An administrator opens **Signup requests**, verifies the applicant’s email and registration or license number, and approves or declines the request. Approval activates the account and creates its portal profile. Student approval requires an active route. Declining removes the pending account so the applicant can apply again.

| Role | Workflows |
| --- | --- |
| Administrator | Review the live dashboard, manage student and driver accounts, assign drivers to routes, register buses, place route stops on the map, set schedules for each direction, assign and cancel trips, review or correct attendance, export attendance as CSV, and publish announcements. |
| Driver | Plan the assigned route's stops on the map, see riders grouped by stop, view assigned trips, preview the boarding list, start a trip, record Present or Absent for each student, complete the trip, and read announcements. |
| Student | Pin a home location to get the nearest stop, view the route map, pickup and drop-off times, upcoming trips with the bus and driver, announcements, notifications, and personal attendance history and rate, with a CSV download. |

1. Sign in as the administrator. Create an active route, place its stops on the map (or assign the route to a driver, who places them under **My route**), and create a morning and a return schedule on the intended trip day.
2. Register an active bus. Have the driver and students submit their signup forms. Open **Signup requests** as the administrator, assign each student to the route, and approve the requests.
3. Create a trip with that route, bus, and driver. If you attach a recurring schedule, choose a day it operates.
4. Sign in as the driver, select the trip from **Assigned trips**, and start it. Open its boarding list, mark every student, save attendance, then complete the trip.
5. Sign in as a student. Pin a home under **My route** to get the nearest stop and its pickup time, then check the dashboard and the recorded result in **My attendance**. Use the administrator's **Attendance** register to demonstrate a correction.

## Maps and routing

Route maps use [Leaflet](https://leafletjs.com) with [OpenStreetMap](https://www.openstreetmap.org/copyright) tiles. Stop times come from the [OSRM](https://project-osrm.org) demo server, with a bus factor of 1.25 on car times and 60 seconds at each stop. Air University (33.713944 N, 73.025864 E) ends every morning run and starts every return run. The `Campus` and `Routing` sections of `appsettings.json` hold these values. Set `Routing:OsrmUrl` to your own OSRM server, or leave it empty to estimate times from distance.

The public OSRM servers accept only TLS 1.3, which Windows 10 cannot negotiate. On Windows 10 the route editor fetches the road route in the browser, and the server checks the result before saving it. Home pins stay on the server and are visible only to their student. See [Third-party notices](THIRD_PARTY_NOTICES.md) for licences and usage policies.

## Deploy to Render

TransitX is live at [transitx-xhcr.onrender.com](https://transitx-xhcr.onrender.com).

The repository includes a `Dockerfile` and a Render Blueprint (`render.yaml`) for a free web service in Render's Singapore region. Render builds the container from GitHub on every push to `main`.

1. Sign in at [Render](https://render.com) with GitHub and allow Render to read this repository.
2. Choose **New** > **Blueprint**, select the repository, and apply `render.yaml`.
3. When Render asks for `ConnectionStrings__TransitX`, enter the same connection string as in User Secrets, with two changes: `Root Certificate=/app/Certificates/supabase-root-2021-ca.crt`, which is Supabase's public root CA bundled with the app, and `Maximum Pool Size=5`. Render stores the value as a secret. It never goes into the repository.
4. Wait for the first build and open the `onrender.com` address Render shows.

The container runs in Production with forwarded headers enabled, because Render terminates HTTPS. It listens on the port Render assigns in `PORT`. `/healthz` answers Render's health check without using the database. The Dockerfile sets `DataProtection__KeyStore=Database`, so sign-in and form keys are stored in the `DataProtectionKeys` table and members stay signed in across restarts and redeploys. Local runs keep the keys in the machine's own key store. Apply migrations from a development machine before deploying a version that needs them.

On the free plan the service sleeps after about 15 minutes without visitors, and the next visit takes up to a minute while it starts. Open the site shortly before a demonstration, or choose a paid instance type that does not sleep.

## Verify the release

Run `dotnet test TransitX.sln` for tests that can run without the development database. Run the full suite against the migrated TransitX development database with the following commands. The integration tests use synthetic records and roll back or clean up their changes.

```powershell
$previousDatabaseTestSetting = $env:TRANSITX_RUN_DATABASE_TESTS
try {
    $env:TRANSITX_RUN_DATABASE_TESTS = '1'
    dotnet test TransitX.sln --configuration Release
} finally {
    $env:TRANSITX_RUN_DATABASE_TESTS = $previousDatabaseTestSetting
}
dotnet ef migrations has-pending-model-changes --project src/TransitX -- --environment Development
```

[Completion report](COMPLETION_REPORT.md) | [Development milestones](DEVELOPMENT_PLAN.md) | [Changelog](CHANGELOG.md)
