# Dependency Management & CI Policy

How automated dependency updates and the related CI workflows are configured in
this repository, and the few manual procedures you need when something drifts
out of sync.

## Automated updates (Dependabot)

`.github/dependabot.yml` manages five ecosystems on a weekly (Monday) schedule:
NuGet, npm (`/frontend/web`), Docker (the Dockerfiles, `deploy/k8s` and the database and tool charts in `deploy/helm`), Docker
Compose, and GitHub Actions.

- **Grouping** — non-major bumps are batched into a single `minor-and-patch` PR
  per ecosystem (Docker and GitHub Actions each group into one PR) to cut review
  noise instead of opening one PR per package.
- **Auto-merge** — `.github/workflows/dependabot-auto-merge.yml` auto-approves and
  enables auto-merge for **patch/minor** Dependabot PRs. **Major** bumps are left
  for manual review.
- **Images of databases and tools** (`deploy/k8s`, `deploy/helm` and Compose) never merge by
  themselves, because the required checks do not start them. Check
  `k8s-deployment-test` and the logging stack before you merge.

## Database images

Dependabot does not propose a new **major** of a database. The old data does not
open with only a new image: PostgreSQL needs a dump or `pg_upgrade`, and MongoDB
needs one major at a time. Plan the migration first, then change the image by
hand. MongoDB stays on 7.0 and Redis on 7.2, for the reasons in `dependabot.yml`.

Dependabot cannot read the SQL Server tag (`2022-CU28-GDR1-ubuntu-22.04`). Look for
a new cumulative update by hand and change `deploy/k8s/base/databases/orderdb.yaml` and
`deploy/helm/orderdb/values.yaml`. CI fails when a database chart and its manifest differ.

In Compose only Keycloak, Elasticsearch, Kibana and LocalStack have an exact
version. The other tags move by themselves. Keep the versions in Compose and
`deploy/k8s` the same.

## Nx is upgraded manually, not by Dependabot

Dependabot **ignores** `nx`, `@nx/*`, and `@nrwl/*` (see the `ignore:` block in
`dependabot.yml`).

Nx must be upgraded as a **coordinated set** — `nx` core and every `@nx/*` plugin
have to move together. Piecemeal bumps (e.g. a single `@nx/*` patch inside an
already-declared `^22` range) leave the toolchain split across versions and
generate a `frontend/web/package-lock.json` that `npm ci` rejects with errors
like `Missing @nx/jest@<v> from lock file`, which breaks the `frontend-quality`
CI job. This happened repeatedly before nx was pinned out of Dependabot.

To upgrade Nx, run the official migration instead:

```bash
cd frontend/web
npx nx migrate latest
npx nx migrate --run-migrations
```

Then commit the regenerated `package.json` + `package-lock.json` together.

## Regenerating the micro-frontends lockfile

CI runs `npm ci` in `frontend/web/` under **Node 24.x / npm 11.x**. If the
lockfile ever falls out of sync with `package.json`, regenerate it with the same
npm major CI uses (a newer npm can produce a lock that npm 11's `npm ci`
rejects):

```bash
cd frontend/web
npx -y npm@11 install --package-lock-only --no-audit --no-fund
# verify it is in sync the way CI will see it:
npx -y npm@11 ci --dry-run
```

Commit only `package-lock.json`. Verify locally with
`npx nx run-many --target=lint,test,build --all` before pushing.

## Performance tests are on-demand

`.github/workflows/performance-test.yml` (K6) runs via **`workflow_dispatch`
only** — there is no schedule. It starts the databases and Keycloak with Docker
Compose and the services on the runner, with the local passwords from
`.env.example`. It does not start the Discount service.

Run it manually from the **Actions** tab → *Performance Testing (K6)* → *Run
workflow*, choosing a `test_type` (`smoke`, `stress`, `spike`, or `soak`).
