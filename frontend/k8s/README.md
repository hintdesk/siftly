# Frontend deployment

Build the image from the `frontend` directory:

```powershell
docker build -t <registry>/siftly/frontend:<tag> .
```

Publish it through your approved registry process. In `k8s\values.yaml`, set
the image repository and tag, frontend hostname, TLS Secret and ingress class.
Configure `imagePullSecrets` if needed. Create the TLS Secret in the same
namespace as the release, or configure your certificate issuer in the ingress
annotations.

Deploy the backend in the same namespace first. The `/api` ingress path
forwards requests unchanged to `api.serviceName` and `api.servicePort`; the
defaults match the backend chart installed with release name `siftly`. Update
them if that release uses a different name. The `/` path goes to Nginx, which
serves the Angular app and falls back to `index.html` for client-side routes.
If the ingress does not route `/api` to the backend, Nginx returns 404 rather
than serving the app HTML as an API response.

Set the backend's `Frontend__Origin` to the frontend's exact HTTPS origin.
Then install the chart:

```powershell
helm upgrade --install siftly-frontend .\k8s --namespace <namespace> --wait
```

The browser must access the frontend through HTTPS so its authentication and
antiforgery cookies work. Configure your ingress controller to honor the
`ssl-redirect` annotation.
