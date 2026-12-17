# TrackSure AU

TrackSure AU is a university transport portal for the Visual Programming semester project. It uses Blazor Interactive Server, Bootstrap, ASP.NET Core Identity, and EF Core with Npgsql. Data lives in the dedicated Supabase PostgreSQL project.

## Visual Studio 2022 setup

Use Visual Studio 2022 17.14 with the **ASP.NET and web development** workload and the .NET 9 SDK. The project targets .NET 9 for compatibility with the semester environment. Microsoft has ended support for .NET 9. [Microsoft .NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy)

1. Open `TrackSure.AU.sln` and set **TrackSure.AU** as the startup project.
2. Configure the development database, apply migrations, and provision the administrator as described below.
3. Select the **https** launch profile and press **F5**. The application opens at [https://localhost:7018](https://localhost:7018).

From PowerShell in the repository directory, the equivalent launch commands are:

```powershell
dotnet build TrackSure.AU.sln
dotnet run --project src/TrackSure.AU --launch-profile https
```

If the browser cannot verify the local HTTPS certificate, check it with `dotnet dev-certs https --check --trust`. Use `dotnet dev-certs https --trust` to install trust when needed.

## Configure and migrate the database

The development machine is configured for the dedicated `tracksure-au` Supabase project. On another machine, open **Connect** in that project and choose **Session pooler** for an IPv4-only network. Download the PostgreSQL CA from Supabase **Database Settings**. [Supabase PostgreSQL connection guide](https://supabase.com/docs/guides/database/connecting-to-postgres)

Right-click **TrackSure.AU** in Visual Studio and select **Manage User Secrets**. Add the Npgsql connection string using the project's host, username, database password and local certificate path. The example uses forward slashes so the Windows path fits JSON syntax.

```json
{
  "ConnectionStrings:TrackSure": "Host=POOLER_HOST;Port=5432;Database=postgres;Username=postgres.PROJECT_REF;Password=DATABASE_PASSWORD;SSL Mode=VerifyFull;Root Certificate=C:/path/to/supabase-ca.crt;Maximum Pool Size=10"
}
```

For deployment, supply the equivalent setting through `ConnectionStrings__TrackSure` and make the CA readable at the specified path. Set `Transport__TimeZone` to override the default university time zone, `Asia/Karachi`.

Run the migrations from the solution directory. PostgreSQL creates the application tables in the `tracksure` schema and uses the `btree_gist` extension to enforce non-overlapping assignments. [Database schema](DATABASE_SCHEMA.md)

```powershell
dotnet tool restore
dotnet ef database update --project src/TrackSure.AU -- --environment Development
dotnet ef migrations list --project src/TrackSure.AU -- --environment Development
```

## Provision the first administrator

After applying migrations, run this once from an interactive PowerShell window in the repository directory.

```powershell
dotnet run --project src/TrackSure.AU --launch-profile https -- --provision-admin
```

Enter your name, email, and a password with at least 12 characters, including uppercase, lowercase, a digit, and a symbol. Password input is hidden. Setup hashes the password with Identity and creates the first administrator and the three roles in one transaction.

## Demonstrate the application

The landing page links to separate sign-ins for [Students](https://localhost:7018/login/student), [Drivers](https://localhost:7018/login/driver), and [Administrators](https://localhost:7018/login/admin). A successful role-specific sign-in opens that role's dashboard directly. New users can choose [Student signup](https://localhost:7018/signup/student) or [Driver signup](https://localhost:7018/signup/driver) and choose their own password.

An administrator opens **Signup requests**, verifies the applicant’s email and registration or license number, and approves or declines the request. Approval activates the account and creates its portal profile. Student approval requires an active route. Declining removes the pending account so the applicant can apply again.

| Role | Workflows |
| --- | --- |
| Administrator | Review the live dashboard, manage student and driver accounts, register buses, configure route stops and schedules, assign and cancel trips, and review or correct attendance. |
| Driver | View assigned trips, preview the boarding list, start a trip, record Present or Absent for each student, and complete the trip. |
| Student | View the route, bus, stops, service schedule, trip status, and personal attendance history and rate. |

1. Sign in as the administrator. Create an active route, add ordered stops, and create a schedule on the intended trip day.
2. Register an active bus. Have the driver and students submit their signup forms. Open **Signup requests** as the administrator, assign each student to the route, and approve the requests. **Transport accounts** also supports direct administrator provisioning.
3. Create a trip with that route, bus, and driver. If you attach a recurring schedule, choose a day it operates.
4. Sign in as the driver, select the trip from **Assigned trips**, and start it. Open its boarding list, mark every student, save attendance, then complete the trip.
5. Sign in as a student. Check the route and schedule on the dashboard and the recorded result in **My attendance**. Use the administrator's **Attendance** register to demonstrate a correction.

## Verify the release

Run `dotnet test TrackSure.AU.sln` for tests that can run without the development database. Run the full suite against the migrated TrackSure AU development database with the following commands. The integration tests use synthetic records and roll back or clean up their changes.

```powershell
$previousDatabaseTestSetting = $env:TRACKSURE_RUN_DATABASE_TESTS
try {
    $env:TRACKSURE_RUN_DATABASE_TESTS = '1'
    dotnet test TrackSure.AU.sln --configuration Release
} finally {
    $env:TRACKSURE_RUN_DATABASE_TESTS = $previousDatabaseTestSetting
}
dotnet ef migrations has-pending-model-changes --project src/TrackSure.AU -- --environment Development
```

[Completion report](COMPLETION_REPORT.md) | [Development milestones](DEVELOPMENT_PLAN.md) | [Changelog](CHANGELOG.md)
