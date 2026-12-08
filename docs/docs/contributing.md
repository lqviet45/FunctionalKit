# Contributing and releases

## Build and test

```bash
dotnet build
dotnet test tests/FunctionalKit.Tests              # unit tests
dotnet test tests/FunctionalKit.IntegrationTests   # real Redis and RabbitMQ through Testcontainers (needs Docker)
```

Integration tests pull `redis:7-alpine` and `rabbitmq:4-alpine`. Set `FK_TEST_REDIS_IMAGE` and `FK_TEST_RABBITMQ_IMAGE` to use other images or a registry mirror.

## Repository layout

| Folder | Contents |
|---|---|
| `src/` | One folder per package |
| `tests/` | Unit and integration tests |
| `samples/` | A minimal API using the packages |
| `templates/` | The `dotnet new functionalkit-api` template |
| `docs/` | This site (docfx) |

Shared settings and the version number are in `Directory.Build.props`; package versions in `Directory.Packages.props`.

## This site

The site is built with [docfx](https://dotnet.github.io/docfx/). Pages are Markdown in `docs/`; the API reference is generated from the XML comments in `src/`.

```bash
dotnet tool install -g docfx
docfx docs/docfx.json --serve   # http://localhost:8080
```

It is published to GitHub Pages by the `Docs` workflow when a change to `docs/`, `src/` or `README.md` is merged into `main`.

## Releasing

The `CI/CD` workflow runs only when a pull request is merged into `main`, never on pull requests or other branches. It builds, runs both test suites, packs every package, builds a project from the template, then publishes to nuget.org.

To release, bump `<Version>` in `Directory.Build.props` and the template's `FunctionalKitVersion` default in `templates/FunctionalKit.Templates/content/FunctionalKitApi/.template.config/template.json` (the build fails if they differ). A merge without a version bump publishes nothing.

Publishing uses NuGet Trusted Publishing, so no API key is stored: it needs a Trusted Publishing policy on nuget.org for this repository and workflow `ci-cd.yml`, and the repository variable `NUGET_USER` set to the nuget.org user name.
