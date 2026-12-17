# TrackSure AU

TrackSure AU is a Visual Programming semester project for managing university transport. The approved scope covers administrator, driver and student workflows, including trip assignments and manual attendance.

## Run the foundation locally

Open `TrackSure.AU.sln` in Visual Studio 2022 and run the web project with its HTTP profile. From PowerShell, use the installed .NET 9 SDK.

```powershell
dotnet build TrackSure.AU.sln
dotnet run --project src/TrackSure.AU --launch-profile http
```

The foundation uses Blazor Interactive Server. Database, authentication and transport features are tracked in [the development plan](DEVELOPMENT_PLAN.md). The current framework target matches the installed SDK and Visual Studio 2022. Microsoft’s support policy lists newer targets for a supported deployment. [Microsoft .NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy)

See [current progress](PROGRESS.md) for verification and blockers.
