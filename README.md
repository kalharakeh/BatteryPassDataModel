# Battery Pass

Battery Pass is a web application for EU battery passports. A team creates battery families, models and batteries, publishes each battery's passport at its own address (an HTML page and signed JSON, plus an EU-format view for the EU registry), and shares restricted parts with customers, authorities and service partners by role.

It is an ASP.NET Core application on .NET 10 with MongoDB. It runs on AWS Elastic Beanstalk.

Developed by Kassem Al-Harakeh. Licensed to Scania Industrial Batteries AB for internal use: see [LICENSE](LICENSE). Third-party parts and their licences are listed in [NOTICE](NOTICE).

## Folders

| Folder | What |
|---|---|
| `web/` | The application (`BatteryPassWeb.csproj`) |
| `BatteryPassWeb.Tests/` | The tests (xUnit; they start their own throwaway MongoDB) |
| `tools/` | The reset tool (`V3Reset`) and the duplicate e-mail check |
| `scripts/` | The publish scripts |
| `docs/` | Deployment, test and design documents |

## Build and test

```bash
dotnet build web/BatteryPassWeb.csproj
dotnet test BatteryPassWeb.Tests
```

The build stops if `LICENSE`, `NOTICE` or the authorship markers are missing.

## Run locally

Set `MONGODB_URI`, `MONGODB_DB` and `APP_BASE_URL`, then:

```bash
dotnet run --project web/BatteryPassWeb.csproj
```

## Publish

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\publish-elastic-beanstalk.ps1
```

The script publishes a Release build and writes the Elastic Beanstalk bundle to `artifacts\releases\`. See `docs/aws-elastic-beanstalk-deploy.md` for the settings the site needs.
