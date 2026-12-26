# Siftly

This project was generated using [Angular CLI](https://github.com/angular/angular-cli) version 22.3.2.

## Category dashboard

Unlock a mailbox and then select a category to see its classified emails. Messages
are ordered newest first and displayed 10 per page. Long messages show up to
200 characters; select "Show more" to read the full text.

## Mailbox sessions

The landing page lists configured mailbox names. Connect a mailbox or unlock
one with its IMAP password to access its dashboard, categories and Foundry
settings. The password and mailbox bearer token stay only in this tab's
memory; locking the mailbox, refreshing or closing the tab clears them.
After eight hours without a successful authenticated response, the session
expires and its credentials are cleared. Successful API responses can refresh
the in-memory token; an expired session requires unlocking again. You can edit
the connection using the unlocked password, or permanently delete the mailbox
and its imported data after confirmation. Deletion is blocked while a job runs.
Sync and initial import jobs continue on the server after the tab closes,
although their progress is no longer shown in that tab.

Email bodies are encrypted using the mailbox password. After changing that
password, unlock with the new password and run Resync all. Saved emails no
longer present on the IMAP server are removed because their old bodies cannot
be decrypted with the new password.

## Development server

The frontend sends `/api` requests to its own origin. Start the API with its
HTTPS profile on `https://localhost:7041`; the Angular development server
proxies `/api` requests to it. Node.js must trust the ASP.NET Core development
certificate. Trust it once in Windows, then start the frontend:

```powershell
dotnet dev-certs https --trust
npm run start:windows
```

`start:windows` runs `ng serve` with Node's `--use-system-ca` option, so Node
uses the Windows certificate store. If the proxy still reports
`self-signed certificate`, remove expired `CN=localhost` ASP.NET development
certificates from the current user's trusted root store: when several
certificates share that name, Node may pick the wrong one.

For deployment, the frontend Helm chart routes `/api` to the backend at the
ingress while keeping browser requests on the frontend origin. See
[`k8s/README.md`](k8s/README.md).

To start a local development server, run:

```bash
ng serve
```

Once the server is running, open your browser and navigate to `http://localhost:4200/`. The application will automatically reload whenever you modify any of the source files.

## Code scaffolding

Angular CLI includes powerful code scaffolding tools. To generate a new component, run:

```bash
ng generate component component-name
```

For a complete list of available schematics (such as `components`, `directives`, or `pipes`), run:

```bash
ng generate --help
```

## Building

To build the project run:

```bash
ng build
```

This will compile your project and store the build artifacts in the `dist/` directory. By default, the production build optimizes your application for performance and speed.

## Running unit tests

To execute unit tests with the [Vitest](https://vitest.dev/) test runner, use the following command:

```bash
ng test
```

## Running end-to-end tests

For end-to-end (e2e) testing, run:

```bash
ng e2e
```

Angular CLI does not come with an end-to-end testing framework by default. You can choose one that suits your needs.

## Additional Resources

For more information on using the Angular CLI, including detailed command references, visit the [Angular CLI Overview and Command Reference](https://angular.dev/tools/cli) page.
