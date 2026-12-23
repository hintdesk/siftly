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
   traffic to the backend; the application uses Secure authentication cookies.
3. Create a namespace and a Kubernetes Secret named `siftly-api-secrets` in it
   using your approved secret manager. The Secret must contain
   `ConnectionStrings__DefaultConnection` for a reachable SQL Server.
   LocalDB cannot be used from the Linux container. To bootstrap the first
   administrator, also supply both `InitialAdmin__Username` and
   `InitialAdmin__Password`; omit both if an administrator already exists.
   Do not put secret values in Git, Helm values, or command-line arguments.
4. Apply EF Core migrations to that database **before** starting the API.
   For example, from `api`, with `dotnet-ef` version `10.0.16` available
   and `ConnectionStrings__DefaultConnection` supplied securely:

   ```powershell
   dotnet ef database update --project .\Hintdesk.Siftly.Api\Hintdesk.Siftly.Api.csproj --startup-project .\Hintdesk.Siftly.Api\Hintdesk.Siftly.Api.csproj
   ```

5. Apply `keyring-pvc.yaml` in the release namespace. Set a storage class if
   your cluster has no suitable default. The volume must be writable by
   UID/GID 1654 and support the pod's `fsGroup`. Protect and back up this
   volume: Data Protection keys are stored there and are not encrypted by
   the application at rest. Losing them makes saved mailbox passwords and
   Foundry keys unreadable and invalidates existing cookies. When moving an
   existing database from another environment, migrating the key ring alone
   may not be enough: the Data Protection application discriminator must
   also remain the same. Plan and test that migration before deploying
   against existing encrypted data.

## Deploy

After preparing the namespace, Secret, TLS certificate, database and PVC,
use the chart from your accessible Helm registry:

```powershell
kubectl apply -n <namespace> -f .\k8s\keyring-pvc.yaml
helm upgrade --install siftly oci://<helm-registry>/bitnamicharts/aspnet-core `
  --version 7.0.13 --namespace <namespace> -f .\k8s\values.yaml --wait
```

The PVC is separate from the Helm release; do not delete it during upgrades
or uninstall. The values use one replica and `Recreate` to avoid concurrent
pods sharing a ReadWriteOnce volume. TCP probes check only that the API port
is listening; they do not prove that SQL Server or Azure is healthy.
