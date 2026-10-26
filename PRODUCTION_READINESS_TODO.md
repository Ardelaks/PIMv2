# PIM – Production Readiness To-Do (IIS)

**Source:** pre-production security audit (static review), 2026-10-16
**Scope:** `PIM.Backend`, `PIM.Frontend`, `appsettings*.json`, `IIS_DEPLOYMENT_GUIDE.md`, `ARCHITECTURE_2_MACHINE_PLAN.md`
**Related:** `SECURITY_TODO.md` (F-xx IDs from the previous audit are referenced where items overlap)

> Tick each item (`[x]`) only after it is implemented **and** verified. IDs (H-x / M-x / L-x) match the audit report — do not renumber.

## Status summary

| Priority | Items | Done |
|---|---|---|
| 🟠 High – before go-live (deployment / infra) | 2 | 0 |
| 🟡 Medium – before go-live (code + config) | 9 | 0 |
| 🔵 Low – backlog | 8 | 0 |
| 🧪 Post-deployment verification | 1 | 0 |

**Recommended order:** H-1, H-2 → M-1, M-2, M-3, M-5 → M-7, M-8 → M-4, M-6, M-9 → Low items → verification.

---

## 🟠 HIGH

### H-1 — Separate deployment of Frontend and Backend (folders, app pools, secrets)
**Where:** `IIS_DEPLOYMENT_GUIDE.md:46`, `:55-58`, `:92-110`, `:113-127`
**Problem:** `dotnet publish PIM.sln -o <one folder>` merges both apps (config files overwrite each other); one app pool gives the DMZ gateway the JWT secret and Oracle password.

- [ ] Publish each project to its own folder:
      ```powershell
      dotnet publish PIM.Backend\PIM.Backend.csproj  -c Release -o C:\Publish\PIM.Backend
      dotnet publish PIM.Frontend\PIM.Frontend.csproj -c Release -o C:\Publish\PIM.Frontend
      ```
- [ ] Create two app pools: `PIM_Frontend_Pool` (ApplicationPoolIdentity, no network rights) and `PIM_Backend_Pool` (gMSA with share access)
- [ ] Frontend pool gets **only** `BackendApi__ApiKey`
- [ ] Backend pool gets `Backend__JwtSecret`, `Backend__ApiKey`, `OracleDb__Password`
- [ ] Remove "Sposób B" (secrets in `web.config`) from the guide or mark it as diagnostics-only
- [ ] Update `IIS_DEPLOYMENT_GUIDE.md` §3–§5 accordingly

### H-2 — Encrypt and restrict Gateway → Backend traffic
**Where:** `PIM.Frontend/appsettings.Example.json:10`, `PIM.Frontend/Program.cs:29,152`, `ARCHITECTURE_2_MACHINE_PLAN.md:151`, `PIM.Backend/appsettings.Example.json:9-15`
**Problem:** passwords, Bearer tokens and `X-API-Key` cross the LAN over HTTP; the `Kestrel 127.0.0.1` binding is ignored under IIS in-process hosting.

- [ ] Add an HTTPS binding (internal CA certificate) to the Backend site, bound to the internal NIC only
- [ ] Set `BackendApi__BaseUrl=https://<backend-host>` on the Frontend
- [ ] Change the hard-coded fallback `http://localhost:50086` in `PIM.Frontend/Program.cs:29,152` to fail at startup when `BackendApi:BaseUrl` is missing
- [ ] Windows Firewall on Machine 2: allow 443 inbound **only** from the Frontend server IP
- [ ] IIS `ipSecurity` on the Backend site allowing only the Frontend IP (see M-9 template)
- [ ] Remove the misleading `Kestrel` section from `PIM.Backend/appsettings.Example.json` (or document that it applies only outside IIS)
- [ ] *(Optional)* mTLS client certificate on the gateway `HttpClient` (closes F-15 follow-up)
- [ ] Update `ARCHITECTURE_2_MACHINE_PLAN.md` diagram: `HTTPS + X-API-Key`

---

## 🟡 MEDIUM

### M-1 — Block development config and secrets from production
**Where:** `PIM.Backend/appsettings.Development.json:9-10`, `PIM.Frontend/appsettings.Development.json:10`, `PIM.Backend/Program.cs:27-37`, `PIM.Frontend/Program.cs:89-93`

- [ ] Exclude dev/example config from publish in **both** `.csproj` files:
      ```xml
      <ItemGroup>
        <Content Update="appsettings.Development.json;appsettings.Example.json" CopyToPublishDirectory="Never" />
      </ItemGroup>
      <PropertyGroup Condition="'$(Configuration)' == 'Release'">
        <DebugType>none</DebugType>
      </PropertyGroup>
      ```
- [x] Backend startup guard: reject `Backend:JwtSecret` / `Backend:ApiKey` containing `DEV-ONLY` when not in Development
- [ ] Frontend startup guard: same check for `BackendApi:ApiKey`
- [x] Add a global `UseExceptionHandler` (generic JSON error + log with `errorId`) in Backend when not in Development — register it as the **first** middleware
- [x] Verify the publish output contains no `appsettings.Development.json`, `appsettings.Example.json` or `*.pdb`

### M-2 — Enforce "Archiwum" / loose-file visibility on the server (BFLA)
**Where:** `PIM.Frontend/wwwroot/index.html:1160-1195` (client-only filter); `PIM.Backend/Program.cs:220-338` (no role check on read endpoints)

- [x] Add `FileSystemService.EnsureVisibleTo(string resolvedPath, AuthenticatedUser user)`:
      - admin → allow
      - any path segment equal to `ARCHIWUM` (case-insensitive) or containing `~` (8.3 short-name bypass) → `UnauthorizedAccessException`
      - file at root or producer level (relative path segments ≤ 2) → `UnauthorizedAccessException`
- [x] Call it in `/ls`, `/search`, `/meta`, `/text`, `/sha256`, `/raw` (pass `context.Items["User"]`)
- [x] Filter `Items` returned by `/ls` and `/search` with the same rule for non-admins
- [ ] Keep the client-side filter as UX only
- [x] Test: `user` role → `GET /api/fs/ls?path=\X\Y\ARCHIWUM` returns 403; `/raw` on an archived file returns 403

### M-3 — Make HTML sanitization fail-closed
**Where:** `PIM.Frontend/wwwroot/index.html:1398-1400`, `:1512-1514`, `:1568-1570`

- [ ] Add a helper and use it in all three places (remove the `: rawHtml` fallback):
      ```js
      function sanitizeOrFail(html, opts) {
          if (typeof DOMPurify === 'undefined' || !DOMPurify.isSupported) throw new Error('Sanitizer unavailable');
          return DOMPurify.sanitize(html, opts);
      }
      ```
- [ ] Show the existing "Błąd podglądu" message when the sanitizer is unavailable

### M-4 — Remove the session token from JavaScript reach and tighten the CSP (F-16, F-19)
**Where:** `index.html:599` (`sessionStorage`), `index.html:393` (inline `<script>`), `index.html:114,153` (inline `onsubmit`), `PIM.Frontend/Program.cs:114`

- [ ] Move the inline `<script>` block from `index.html` to `wwwroot/js/app.js`
- [ ] Replace inline `onsubmit="…"` handlers with `addEventListener`
- [ ] Change CSP to `script-src 'self'` (drop `'unsafe-inline'`)
- [ ] Gateway: on `/api/fs/login` success, store the token in a cookie `__Host-pim` (`HttpOnly; Secure; SameSite=Strict; Path=/`) and strip `token` from the response body
- [ ] Gateway: for proxied requests, convert the cookie into `Authorization: Bearer …`
- [ ] Gateway: on `/api/fs/logout`, delete the cookie
- [ ] CSRF: require a custom header (e.g. `X-Requested-With: pim`) on POST requests at the gateway
- [ ] Frontend JS: stop storing the token; keep only `username`, `role`, `nopr` for display

### M-5 — Fix account-lockout DoS (lockout keyed on gateway IP)
**Where:** `PIM.Backend/Program.cs:120`, `PIM.Backend/Services/AuthService.cs:251`, `PIM.Frontend/Program.cs:172-180`

- [ ] Gateway: **after** the header-copy loop, overwrite the client IP header:
      ```csharp
      requestMessage.Headers.Remove("X-PIM-Client-IP");
      requestMessage.Headers.Add("X-PIM-Client-IP", context.Connection.RemoteIpAddress?.ToString() ?? "unknown");
      ```
- [x] Backend `/login`: use `X-PIM-Client-IP` (trusted only because the API-key middleware runs first), falling back to `RemoteIpAddress`
- [x] Test: 5 failed logins from IP A do not lock out the same user from IP B

### M-6 — Malicious upload protection (F-18)
**Where:** `PIM.Backend/Services/FileUploadService.cs:22-27`

- [x] Decide with the business whether `.xlsm` is required; remove it from `AllowedExtensions` if not
- [x] Write uploads to a temp/quarantine file first, scan with Defender (`MpCmdRun.exe -Scan -ScanType 3 -File <tmp> -DisableRemediation`) or AMSI, then move to the share
- [x] Reject the upload when the scan fails or detects a threat

### M-7 — Remove TEST resources and mock fallbacks from production paths
**Where:** `PIM.Backend/appsettings.Example.json:26`, `FileUploadService.cs:408`, `FileSystemService.cs:566-569`, `FileUploadService.cs:75-78`, `OracleConnectionFactory.cs:30-33`

- [ ] Set production `FileSystem:RootPath` (not `PIM_TEST`)
- [ ] Make the audit table name configurable (`OracleDb:AuditTable`) and point it at the production table (not `PIM_TEST_LOG`)
- [ ] Call `GetOracleDescriptionMock` only in Development; in production return an error block
- [ ] Hard-coded file-type fallback list: Development only; in production return an error
- [ ] Remove hard-coded defaults `192.168.100.4`, `polmhurt`, `HURT` from `OracleConnectionFactory`; fail when config is missing

### M-8 — Least-privilege Oracle account *(verify with DBA)*
**Where:** `PIM.Backend/appsettings.Example.json:33`, `OracleConnectionFactory.cs:33`

- [ ] Confirm the privileges of `HURT`
- [ ] Create a dedicated `PIM_APP` account with only:
      - `SELECT` on `SOPR` (`SKRT`, `STRN`, `NOPR`), `RLP`, `TWR`, `PRD`, `SLZ`
      - `INSERT` on the audit table
- [ ] *(Better)* Expose login verification via a view/function so `SOPR.STRN` hashes are not directly selectable
- [ ] Update `OracleDb:UserId` and `OracleDb__Password`

### M-9 — Add IIS hardening `web.config` to both projects
**Where:** missing in both projects; `PIM.Frontend/Program.cs:81-84` and `PIM.Backend/Program.cs:19-22` (Kestrel limits are ignored under IIS)

- [ ] Add `PIM.Frontend/web.config`
- [x] Add `PIM.Backend/web.config` containing:
      - `aspNetCore` with `hostingModel="inprocess"`, `stdoutLogEnabled="false"`, `ASPNETCORE_ENVIRONMENT=Production`
      - `requestFiltering removeServerHeader="true" allowDoubleEscaping="false"`
      - `requestLimits maxAllowedContentLength="104857600" maxUrl="4096" maxQueryString="4096"`
      - `verbs allowUnlisted="false"` → `GET`, `HEAD`, `POST`
      - `hiddenSegments` → `logs`; deny `.pdb`, `.map`
      - `customHeaders` → `<remove name="X-Powered-By" />`
      - `httpErrors existingResponse="PassThrough"`
      - Backend only: `ipSecurity allowUnlisted="false"` + Frontend IP
- [x] Align `maxAllowedContentLength` with `FileSystem:MaxFileSizeMB` (+ multipart overhead)
- [ ] Remove or document the now-ineffective `ConfigureKestrel` limits; configure `IISServerOptions.MaxRequestBodySize` if needed

---

## 🔵 LOW

### L-1 — Internal path disclosure
- [x] Remove `rootPath` from the unauthenticated `/api/fs/version` response (`PIM.Backend/Program.cs:215`)
- [x] Return only relative paths to the client (`FileItemDto.Path`, `DirectoryListResult.CurrentPath/ParentPath`); resolve on the server
- [ ] Update `index.html` navigation to use `relativePath`

### L-2 — Finish F-10 (exception messages returned to client)
- [x] Replace `ex.Message` in responses with the `errorId` pattern: `FileUploadService.cs:149`, `:230`, `:255`, `:304`
- [x] Return a relative path instead of the full UNC path in `UploadResult.FilePath` (`:226`, `:300`)

### L-3 — Harden custom JWT handling
**Where:** `PIM.Backend/Services/AuthService.cs:48-144`
- [x] Make `exp` mandatory (reject tokens without it)
- [x] Add and validate `iss` and `aud` claims
- [x] Validate header `alg == "HS256"` and `typ == "JWT"`
- [x] Shorten token lifetime (30–60 min) and add refresh or sliding expiry
- [ ] *(Tech debt)* Persist revocations (Oracle/Redis) or migrate to `Microsoft.AspNetCore.Authentication.JwtBearer`

### L-4 — Gateway header allowlist
**Where:** `PIM.Frontend/Program.cs:172-176`, `:198-205`
- [ ] Forward only `Authorization`, `Accept`, `Accept-Language`, `Range`, `If-None-Match`, `If-Modified-Since`
- [ ] Do not copy `Server`, `X-Powered-By`, `Connection`, `Keep-Alive`, `Transfer-Encoding` from backend responses

### L-5 — Remove leftover development artifacts
- [ ] Delete root `Properties/launchSettings.json` (legacy, binds `0.0.0.0`)
- [ ] Delete root `bin/` and `obj/` (contain the compiled unauthenticated legacy `PIM.dll`)
- [ ] Confirm no `.pdb` files are deployed (covered by M-1 `DebugType none`)
- [ ] *(Optional)* Strip the `sourceMappingURL` comment from `wwwroot/lib/dompurify/purify.min.js`

### L-6 — Fix upload path check and overwrite race
**Where:** `PIM.Backend/Services/FileUploadService.cs:176-177`, `:185-221`
- [x] Replace the no-op check with `if (!canonicalNewFilePath.StartsWith(dirInfo.FullName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) reject;`
- [x] Open the new file with `FileMode.CreateNew` to avoid silent overwrites under concurrent uploads
- [x] Reject empty generated base names (e.g. `".pdf"`)

### L-7 — Header and host cleanup
- [ ] Remove the manual `Strict-Transport-Security` header (`PIM.Frontend/Program.cs:111`) — `UseHsts()` already sends it
- [ ] Set `AllowedHosts` to the real hostname in both production `appsettings.json` files

### L-8 — Search load limiting and unhandled exceptions
- [ ] Add a separate `search` rate-limit partition in the gateway (e.g. 20/min per IP) for `/api/fs/search`
- [x] Ensure `/text` and `/sha256` errors go through the global exception handler (M-1) and return generic messages

---

## 🔧 Documentation / deployment guide updates

- [ ] `IIS_DEPLOYMENT_GUIDE.md:84` — replace `Get-Random` key generation with a CSPRNG:
      ```powershell
      $b = New-Object byte[] 48; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); [Convert]::ToBase64String($b)
      ```
- [ ] Use **different** values for `Backend__JwtSecret` and `Backend__ApiKey`
- [ ] `IIS_DEPLOYMENT_GUIDE.md:134` — change verification URLs to `https://`
- [ ] Add a TLS section: disable SSL 2/3, TLS 1.0/1.1, 3DES/RC4; enable TLS 1.2/1.3
- [ ] Add a folder-ACL section: site folders Read & Execute for the pool identity only; `logs\` Modify only; share Modify for the backend gMSA on the PIM root only
- [ ] Restrict ACLs on `%windir%\system32\inetsrv\config\applicationHost.config` (pool env vars are stored in plain text)
- [ ] Remove Default Web Site, WebDAV and Directory Browsing
- [ ] Update `SECURITY_TODO.md`: F-10 is not fully complete (see L-2)

---

## 🧪 Post-deployment verification

- [ ] `curl -sI https://<frontend>/` → HSTS, CSP, `X-Content-Type-Options`, `X-Frame-Options` present; **no** `Server` / `X-Powered-By`
- [ ] `curl https://<backend>/api/fs/version` from a non-gateway host → refused / 404
- [ ] 4th `POST /api/fs/login` within one minute from the same IP → HTTP 429
- [ ] `user` role → `ARCHIWUM` paths return 403 (M-2)
- [ ] `/lib/dompurify/purify.min.js` returns 200
- [ ] Publish output contains no `appsettings.Development.json` and no `*.pdb`
- [ ] Test upload creates a row in the **production** audit table (also closes F-13 open item)
- [ ] Event Viewer → Application: no startup exceptions, no `DEV-ONLY` guard failures
- [ ] `ASPNETCORE_ENVIRONMENT` is `Production` on both pools/sites
