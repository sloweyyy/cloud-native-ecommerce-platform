# Frontend

This folder contains the platform's web application.

| Folder | Status | Stack | What it is |
|---|---|---|---|
| [`web/`](web/) | ✅ Current | React 19, Nx, Webpack Module Federation, Ant Design | The storefront and admin dashboard, split into independently deployable micro-frontends |

## `web/`: micro-frontends

A host shell loads remote apps at runtime through Module Federation:

| App | Port | Responsibility |
|---|---|---|
| `host` | 4200 | Shell: routing, authentication, layout, loads the remotes |
| `store` | 4201 | Product browsing and search |
| `checkout` | 4202 | Cart and checkout |
| `account` | 4203 | User profile and order history |
| `admin` | 4204 | Product management, analytics, activity log |

Shared libraries live in `web/packages/` (`app-injector`, `auth-provider`, `shared-layout`).

```bash
cd frontend/web
npm ci
npm start           # starts the host and all remotes
```

All apps call the backend through the Ocelot API gateway (`src/ApiGateways/Ocelot.ApiGateway`, port 8010 by default). See [`web/README.md`](web/README.md) for details.

## The old Angular app

The original Angular single-page app (`legacy-angular/`) was removed. The last commit that has it is [`c01d0814`](https://github.com/sloweyyy/cloud-native-ecommerce-platform/tree/c01d0814/frontend/legacy-angular).
