# TrackSure AU project instructions

- Read the complete TrackSure_AU_VP_Project_Scope.docx before implementation. At the start of each session, read PROGRESS.md and DEVELOPMENT_PLAN.md and check Git status and recent commits.
- Work within the semester repository and its dedicated Supabase development project. The original FYP repository and database are outside this project.
- Use Blazor Interactive Server, Bootstrap and custom CSS, ASP.NET Core Identity, and EF Core with Npgsql. Keep the UI, application services and persistence responsibilities distinct.
- Support Admin, Driver and Student roles. Enforce authorization and record ownership in server operations. Use manual Present/Absent attendance.
- Accept public signup for Student and Driver only. Require administrator review before activating the account or assigning a portal role. Require an active route for student approval.
- Store database and provisioning secrets in .NET User Secrets during development and environment variables on deployment. Review staged changes for credentials.
- Deliver milestones in order. Build, run applicable tests, exercise each affected workflow and update the plan, progress and changelog. Commit each verified milestone and verify its push to the private GitHub repository. Preserve remote history.
