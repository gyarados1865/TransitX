# TrackSure AU

TrackSure AU is a Visual Programming semester project for managing university transport. The approved scope covers administrator, driver and student workflows, including trip assignments and manual attendance.

## Run the foundation locally

Open `TrackSure.AU.sln` in Visual Studio 2022 and run the web project with its HTTP profile. From PowerShell, use the installed .NET 9 SDK.

```powershell
dotnet build TrackSure.AU.sln
dotnet run --project src/TrackSure.AU --launch-profile http
```

The project uses Blazor Interactive Server. The current framework target matches the installed SDK and Visual Studio 2022. Use [the development plan](DEVELOPMENT_PLAN.md) to follow the remaining features. Microsoft’s support policy lists newer targets for a supported deployment. [Microsoft .NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy)

## Configure the development database

Use a dedicated Supabase project. In the Supabase dashboard, open **Connect** and select **Session pooler** for a machine without a direct IPv6 route. Download the PostgreSQL CA from Supabase Database Settings. [Supabase PostgreSQL connection guide](https://supabase.com/docs/guides/database/connecting-to-postgres)

In Visual Studio, right-click the web project and select **Manage User Secrets**. Add a `ConnectionStrings:TrackSure` value using Npgsql's format. Fill in the host, username, password and certificate path from your development project. Use forward slashes in the Windows path to fit JSON syntax.

```json
{
  "ConnectionStrings:TrackSure": "Host=POOLER_HOST;Port=5432;Database=postgres;Username=postgres.PROJECT_REF;Password=DATABASE_PASSWORD;SSL Mode=VerifyFull;Root Certificate=C:/path/to/supabase-ca.crt;Maximum Pool Size=10"
}
```

Use `ConnectionStrings__TrackSure` for the equivalent deployment environment variable. With the development connection set, apply migrations from the solution directory.

```powershell
dotnet tool restore
dotnet ef database update --project src/TrackSure.AU -- --environment Development
```

Run the rollback-only integration tests against the migrated development project.

```powershell
$env:TRACKSURE_RUN_DATABASE_TESTS = '1'
dotnet test TrackSure.AU.sln
Remove-Item Env:TRACKSURE_RUN_DATABASE_TESTS
```

## Provision the first administrator

After applying migrations, use the development machine's PowerShell window. The setup command prompts for a name, email and password. Password entry is hidden and Identity stores its hash.

```powershell
dotnet run --project src/TrackSure.AU --launch-profile http -- --provision-admin
```

Enter a password with at least 12 characters, including uppercase, lowercase, a digit and a symbol. Setup creates the three portal roles and the first administrator in one transaction. Once an administrator exists, the setup command declines further administrator creation.

Start the web app and sign in with the new account. Administrators can create Driver and Student accounts from **Create a transport account**. Student account setup requires an active route.

See [current progress](PROGRESS.md) for verification and blockers.
