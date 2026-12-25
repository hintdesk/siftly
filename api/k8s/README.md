# Backend deployment

The Helm values use the Bitnami `aspnet-core` chart version `7.0.13`, like
the reference deployment. They require a prebuilt Siftly image; the chart
does not download the application from Git.

## Prepare

1. Build the image from the `api` directory:

   ```powershell
   docker build -t <registry>/siftly/api:<tag> .
   ```

   Publish it to your registry using your approved process, then replace
   `image.registry`, `image.repository`, and `image.tag` in `values.yaml`.
   Configure `image.pullSecrets` if the registry requires authentication.
2. Set `Frontend__Origin` to the exact HTTPS origin of the frontend. Set
   `ingress.hostname`, `ingress.ingressClassName`, and any issuer annotations
   for your cluster. `ingress.tls: true` expects a TLS Secret named
   `<hostname>-tls` in the release namespace. Route only trusted HTTPS
   traffic to the backend; the application uses a Secure antiforgery cookie.
3. Use a dedicated PostgreSQL database. The application initializes a new
   database and upgrades the existing mailbox-only schema at startup; older
   incompatible schemas still require a new, empty database. The database
   account needs permission to create and alter tables and create indexes.
   Startup uses a PostgreSQL advisory lock so replicas initialize safely.
   The obsolete `EmailMessages.IsBodyEncrypted` column is removed at startup.
4. Create a namespace and a Kubernetes Secret named `siftly-api-secrets` in it
   using your approved secret manager. The Secret must contain
   `ConnectionStrings__DefaultConnection` for that database. Do not put
   secret values in Git, Helm values, or command-line arguments.
5. Apply `keyring-pvc.yaml` in the release namespace, using a storage class
   that supports ReadWriteMany across nodes. The volume must be writable by
   UID/GID 1654 and support the pod's `fsGroup`. All replicas must share this
   key ring. Protect and back it up: its keys are not encrypted by the
   application at rest. Losing it invalidates mailbox sessions and makes
   stored Foundry API keys unreadable. An existing ReadWriteOnce claim
   generally cannot be changed in place; provision a separate ReadWriteMany
   claim and update `extraVolumes` in `values.yaml` when necessary.

## Deploy

After preparing the namespace, Secret, TLS certificate, database and PVC,
use the chart from your accessible Helm registry:

```powershell
kubectl apply -n <namespace> -f .\k8s\keyring-pvc.yaml
helm upgrade --install siftly oci://<helm-registry>/bitnamicharts/aspnet-core `
  --version 7.0.13 --namespace <namespace> -f .\k8s\values.yaml --wait
```

The PVC is separate from the Helm release; do not delete it during upgrades
or uninstall. The values default to one replica; increase `replicaCount` as
needed once shared ReadWriteMany storage is available. TCP probes check only
that the API port is listening; they do not prove that PostgreSQL or Azure
is healthy.

Mailbox passwords are never stored in PostgreSQL. Queued and running jobs
keep their password only in the memory of the pod that accepted them and
continue after the browser tab closes. If that pod stops, its unfinished
jobs are marked failed after their leases expire; unlock the mailbox again
and retry. Running leases are renewed independently of progress updates.

Email bodies are encrypted at rest using a key derived from the mailbox
password. Sync encrypts messages before saving them. Plaintext email bodies
from older versions are not supported.
Existing backups, PostgreSQL write-ahead logs and old database page versions
may still contain plaintext; this upgrade does not securely erase them.
Protect those copies separately. Email headers, metadata and
classification labels are not encrypted. Classification sends decrypted bodies
to the configured Foundry service.

After an IMAP password change, unlock with the new password and run Resync all.
It downloads saved messages again in batches, encrypts them with the new
password and removes saved messages no longer present on the server. If
download or classification fails, existing messages and labels are retained.
If messages cannot be matched safely after an IMAP UID validity change, the
job fails instead of deleting ambiguous messages.

Mailbox unlock attempts are limited per API process and source address.
For multiple replicas, enforce a shared rate limit at a trusted ingress as
well.

The mailbox list and mailbox creation are available without application
authentication. Restrict ingress to trusted users and restrict outbound IMAP
traffic to approved mail servers; otherwise visitors can attempt connections
to arbitrary hosts reachable by the API.

## Debug classification

Classification decision logs are disabled by default. To enable them for a
local API process in PowerShell, set these variables before starting the API:

```powershell
${env:Logging__LogLevel__Hintdesk.Siftly.Api.Services.EmailSyncProcessor} = "Debug"
${env:Logging__LogLevel__Hintdesk.Siftly.Api.Services.ResyncProcessor} = "Debug"
```

In Kubernetes, set the same environment variables on the API pods and inspect
their logs. Each debug entry includes the job ID, email ID, group ID, category
ID and name, model, probability and whether the category was selected.
The entries describe decisions made during the job, not proof the job completed;
check the job status as well. The logs do not include email bodies, sender
addresses, category descriptions, mailbox passwords or API keys. Category
names and identifiers can still be sensitive: restrict log access and turn
debug logging off when finished.

Sync classifies new messages; use Resync all to examine existing messages.
Debug logs only cover jobs run after logging is enabled. The highest-scoring
category in each group is selected, even if its probability is low; equal
scores are resolved by category ID. A category named "Others" is not a
special fallback. Previously classified messages retain their existing labels
until Resync all runs successfully.
