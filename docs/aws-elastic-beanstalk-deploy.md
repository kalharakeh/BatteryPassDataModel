# AWS Elastic Beanstalk Deploy Runbook

> **The live site now runs the new app (DPP V3).** Its cut-over and roll-back are in [aws-v3-cutover.md](aws-v3-cutover.md). This runbook describes how the old app (branch `security/demo-api-hardening`) was first set up.

This runbook deploys the current ASP.NET app to AWS Elastic Beanstalk while keeping the existing MongoDB Atlas database and data.

Target shape:

```text
User -> sib-dpd.eu -> Route 53 -> Elastic Beanstalk load balancer -> app instance -> NAT Gateway fixed IP -> MongoDB Atlas
```

Do not run seed/reset during deployment. Use the same `MONGODB_URI` and `MONGODB_DB` you use now.

## 1. Build the upload zip

From the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\publish-elastic-beanstalk.ps1
```

Upload the zip printed by the script, for example:

```text
artifacts\releases\BatteryPassWeb-elastic-beanstalk-YYYYMMDD-HHMMSS.zip
```

The script adds the Elastic Beanstalk `Procfile` and nginx's upload limit (`.platform/nginx/conf.d/upload-limits.conf`), and removes `.env*` files from the package.

## 2. Create the AWS network first

You are currently in the AWS Elastic Beanstalk console in `eu-north-1`.

Use the same region for VPC, Elastic Beanstalk, ACM, and the load balancer. `eu-north-1` is fine. If `.NET 10` is not available in that region in the Beanstalk platform list, switch to `eu-central-1` and do all steps there instead.

1. In AWS search, type `VPC`.
2. Open **VPC**.
3. Click **Create VPC**.
4. Choose **VPC and more**.
5. Name: `battery-pass-vpc`.
6. IPv4 CIDR: `10.0.0.0/16`.
7. Availability Zones: `2`.
8. Public subnets: `2`.
9. Private subnets: `2`.
10. NAT gateways: **1 NAT gateway**.
11. VPC endpoints: **None**.
12. Click **Create VPC**.

After it finishes:

1. In the VPC sidebar, click **NAT gateways**.
2. Click the NAT gateway for `battery-pass-vpc`.
3. Copy the **Elastic IP address**. This is the only AWS IP MongoDB Atlas should allow.

## 3. Allow only AWS in MongoDB Atlas

In MongoDB Atlas:

1. Open your Atlas project.
2. Go to **Security** -> **Network Access**.
3. Click **Add IP Address**.
4. Paste the NAT Gateway Elastic IP from AWS.
5. Make it `/32`, like:

   ```text
   12.34.56.78/32
   ```

6. Comment: `AWS Elastic Beanstalk NAT`.
7. Save.

Do not add `0.0.0.0/0`.

You may keep your own home/office IP in Atlas if you still want to run the app locally from your PC.

## 4. Create Elastic Beanstalk

Go back to your current page:

```text
Elastic Beanstalk -> Create application
```

Use these values:

1. Environment tier: **Web server environment**.
2. Application name: `battery-pass`.
3. Environment name: `battery-pass-prod`.
4. Platform: **.NET**.
5. Platform branch: **.NET 10 on Amazon Linux 2023**.
6. Application code: **Upload your code**.
7. Upload the zip from `artifacts\releases`.
8. Preset: **Custom configuration**.

If AWS asks for roles:

1. Service role: let AWS create or use `aws-elasticbeanstalk-service-role`.
2. EC2 instance profile: let AWS create or use `aws-elasticbeanstalk-ec2-role`.

## 5. Configure Beanstalk networking

In the Beanstalk create wizard:

1. VPC: choose `battery-pass-vpc`.
2. Instance subnets: choose the **private** subnets.
3. Load balancer subnets: choose the **public** subnets.
4. Public IP address for instances: **disabled** or **unchecked**.
5. Environment type: **Load balanced**.
6. Load balancer type: **Application Load Balancer**.
7. Min instances: `1`.
8. Max instances: `1`.
9. Instance type: start with `t3.micro` or `t3.small`.
10. Health check path: `/`.

## 6. Add environment variables

Add these in Elastic Beanstalk **Environment properties**.

For the first temporary AWS URL test:

```text
ASPNETCORE_ENVIRONMENT=Production
REQUIRE_HTTPS_REDIRECTION=false
MONGODB_URI=<your existing MongoDB Atlas connection string>
MONGODB_DB=<your existing database name>
SESSION_SECRET=<long random value>
EXTERNAL_API_ENCRYPTION_KEY=<32 character random value>
ID_GENERATION_SECRET=<long random value>
BATTERY_PASS_SIGNING_PRIVATE_KEY_BASE64=<the site's P-256 private key, base64 PKCS#8>
APP_BASE_URL=<the site's whole address, https://…>
DPP_ID_BASE_URL=<the same site, https://…>
```

In Production the app doesn't start without the signing key (a value that isn't a P-256 key stops it too), or when `APP_BASE_URL` or `DPP_ID_BASE_URL` isn't a whole `http://` or `https://` address, or when the two aren't the same site (scheme, host and port); the message says which. Make the key once and keep it (never put it in Git or a chat): with another key, every earlier passport shows "Not verified". **Before changing it**, copy the current public key from the start-up log line "After a key change, add this public key to …" into `BATTERY_PASS_SIGNING_TRUSTED_PUBLIC_KEYS` (comma-separated; an entry that isn't a P-256 public key stops the app). The site's key list is `/.well-known/did.json` on the site's address: it must reach the app.

There is no fallback admin in Production: the app doesn't start if `ENABLE_DEMO_ADMIN_FALLBACK` is on, and `DEMO_ADMIN_PASSWORD` has no default. A new live database has no account at all: set `FIRST_TEAM_ACCOUNT_EMAIL` (one address) and `FIRST_TEAM_ACCOUNT_PASSWORD` (a temporary password, at least 12 characters) before the first start, sign in with them, choose your own password, then delete `FIRST_TEAM_ACCOUNT_PASSWORD`. When the database already has a team account the address setting does nothing; a lone team admin who forgot their password uses `TEAM_ACCOUNT_RECOVERY=true` with the same two settings ([passwords-without-e-mail.md](passwords-without-e-mail.md)). The database must be MongoDB with collation support (Atlas has it; Amazon DocumentDB does not).

Demo data, demo accounts and demo tokens are off in Production unless `ENABLE_DEMO_DATA=true` is set; set `ENABLE_DEMO_DATA=false` on the live site anyway (decision 82: the live database holds real product data only). `HEALTH_DIAGNOSTICS=true` stops the start in Production. File uploads (including the team's and cluster admins' file actions) are limited by `FILE_UPLOAD_RATE_LIMIT_PER_WINDOW` (10 per window by default) while rate limiting is on; the limit counts per signed-in person, and per address for a caller who isn't signed in. The public reads (a passport's public data, the home search and the home page with a search text) share `EXTERNAL_API_READ_RATE_LIMIT_PER_WINDOW` (120 per window by default) per address; the window is `RATE_LIMIT_WINDOW_SECONDS` (60). Over a limit a page shows a short sentence, and the API, the `.json` addresses and a passport address asked for data answer `{"error": "Too many requests."}` with 429. The largest file is `MAX_UPLOAD_BYTES` (10 MB). An unknown address shows the "not found" page with 404, except under `/api` and for files; an error in an `/api` call answers `{"error": …}` with 500. The cut-over runbook, section 3 and check 18, has the detail.

The bundle sets nginx's upload limit itself: 105 MB, for the whole site (nginx on Amazon Linux 2023 allows only 1 MB by default, and the Excel load at `/admin/product-data-load` sends up to 100 MB). The app enforces the real limits behind it. There is nothing to configure. Only a proxy you add in front of the site (a CloudFront or WAF rule) would need its own limit.

The EU registry's token check (from `new-app-v3.9`) has four settings, all four or none: `EU_REGISTRY_ISSUER`, `EU_REGISTRY_JWKS_URL`, `EU_REGISTRY_AUDIENCE` and `EU_REGISTRY_ORG_ID`. Each environment has its own values: the EU's test registry for a staging site, the production registry for the live site. Production doesn't start with only some of them, with an address that isn't https, or with a key set that isn't on the issuer's site. The audience is the site's origin with no closing slash (`https://www.sib-scania-eubp.eu`); the organisation ID is copied exactly as the registry shows it. The site must reach the key set over https (outbound 443 to `auth.product-passport.ec.europa.eu`). Keep `Logging:LogLevel:Microsoft.AspNetCore` at `Warning`. The cut-over runbook, section 3 and check 19, has the values and the checks.

The app keeps three more collections, made at start-up: `dataProtectionKeys` (sign-in and form keys, encrypted with a secret made from the signing key: a database copy without that key carries no usable sign-in keys; each environment has its own), `signInAttempts` and `restrictedReads`. Every response carries security headers; the pages load their styles and scripts from the app itself. The cut-over runbook, section 3, says what a back-up, a reset and "Clear demo data" do with them.

The app also checks every published passport against its saved data shortly after it starts and every hour; `DPP_PASSPORT_CHECK=off` turns that off (leave it on). A collection `dpp_removed_passports` is made with its index at start-up.

The app sends no e-mails (decision 144); passwords are handled by hand, see
[passwords-without-e-mail.md](passwords-without-e-mail.md). Optional: the address "Forgot password?" on the log-in page
writes to (the default in `appsettings.json` is the owner's work address):

```text
PASSWORD_HELP_EMAIL=<the password helper's e-mail address>
```

The older `POWER_AUTOMATE_RESET_WEBHOOK_URL`, `POWER_AUTOMATE_RESET_WEBHOOK_SECRET` and `PASSWORD_RESET_APP_NAME` are no
longer read; delete them from the environment properties (left there, they are simply ignored).

Do not upload `.env.local`. Do not put secrets in Git.

## 7. Create and test the temporary public URL

Click **Create environment** or **Submit**.

Wait until the environment health is **Green**.

AWS will give you a temporary URL like:

```text
http://battery-pass-env.eba-2a34ep5k.eu-north-1.elasticbeanstalk.com
```

Open it and check the public homepage, registry pages, and `/help` API workbench.

While using this temporary Beanstalk URL, keep these environment properties:

```text
APP_BASE_URL=http://battery-pass-env.eba-2a34ep5k.eu-north-1.elasticbeanstalk.com
APP_URL=http://battery-pass-env.eba-2a34ep5k.eu-north-1.elasticbeanstalk.com
DPP_ID_BASE_URL=http://battery-pass-env.eba-2a34ep5k.eu-north-1.elasticbeanstalk.com
REQUIRE_HTTPS_REDIRECTION=false
```

The temporary external API base URL is:

```text
http://battery-pass-env.eba-2a34ep5k.eu-north-1.elasticbeanstalk.com/api/external/v1
```

The `/help` request workbench uses the current browser host, so when `/help` is opened on Beanstalk it sends API calls to Beanstalk. When the domain is later connected, the same workbench will use the domain automatically.

This URL is good for temporary testing. The real public URL should be `https://sib-dpd.eu` once the domain and HTTPS certificate are ready.

## 8. Create Route 53 hosted zone

In AWS:

1. Search `Route 53`.
2. Open **Route 53**.
3. Click **Hosted zones**.
4. Click **Create hosted zone**.
5. Domain name: `sib-dpd.eu`.
6. Type: **Public hosted zone**.
7. Click **Create hosted zone**.

Route 53 shows 4 nameservers.

At the registrar where `sib-dpd.eu` was bought:

1. Open domain settings.
2. Find **Nameservers**.
3. Choose **Custom nameservers**.
4. Paste the 4 Route 53 nameservers.
5. Save.

If the domain already has email, copy existing MX/TXT records into Route 53 before changing nameservers.

## 9. Request HTTPS certificate

In AWS, stay in the same region as Beanstalk, for example `eu-north-1`.

1. Search `Certificate Manager`.
2. Open **AWS Certificate Manager**.
3. Click **Request certificate**.
4. Choose **Request a public certificate**.
5. Add:

   ```text
   sib-dpd.eu
   www.sib-dpd.eu
   ```

6. Validation method: **DNS validation**.
7. Request.
8. Click **Create records in Route 53**.
9. Wait until status is **Issued**.

## 10. Add HTTPS to Beanstalk

In Elastic Beanstalk:

1. Open `battery-pass-prod`.
2. Go to **Configuration**.
3. Open **Load balancer**.
4. Click **Edit**.
5. Add listener:

   ```text
   Port: 443
   Protocol: HTTPS
   Certificate: sib-dpd.eu certificate
   ```

6. Save/apply.

## 11. Point sib-dpd.eu to Beanstalk

In Route 53 hosted zone `sib-dpd.eu`, create record 1:

```text
Record name: empty
Type: A
Alias: Yes
Route traffic to: Elastic Beanstalk environment
Region: eu-north-1
Environment: battery-pass-prod
```

Create record 2:

```text
Record name: www
Type: A
Alias: Yes
Route traffic to: Elastic Beanstalk environment
Region: eu-north-1
Environment: battery-pass-prod
```

Wait a few minutes, sometimes longer, then test:

```text
https://sib-dpd.eu
https://www.sib-dpd.eu
```

## 12. Turn HTTPS enforcement back on

After `https://sib-dpd.eu` works:

1. Go to Elastic Beanstalk.
2. Open `battery-pass-prod`.
3. Go to **Configuration**.
4. Open **Software** or **Environment properties**.
5. Change:

   ```text
   REQUIRE_HTTPS_REDIRECTION=true
   APP_BASE_URL=https://sib-dpd.eu
   APP_URL=https://sib-dpd.eu
   DPP_ID_BASE_URL=https://sib-dpd.eu
   ```

6. Apply.
7. Test:

   ```text
   http://sib-dpd.eu
   ```

   It should redirect to:

   ```text
   https://sib-dpd.eu
   ```

## 13. Updating a site that already runs

After an update to a newer version of the app:

- **Back up the database first.** The earlier version of the app can't open a database the new one has written to once a model is answered, a passport is published or a copy of product data is made (it answers 500, for example "Element 'CadmiumOrLeadAboveLimit' does not match any field"). Going back needs the back-up: take an Atlas snapshot or a `mongodump` before you update, and note which one it is.
- **Check the settings.** Production doesn't start without `BATTERY_PASS_SIGNING_PRIVATE_KEY_BASE64`, or when `APP_BASE_URL` or `DPP_ID_BASE_URL` isn't a whole http(s) address, or when the two are different sites. If the signing key changes, list the earlier public key in `BATTERY_PASS_SIGNING_TRUSTED_PUBLIC_KEYS` first. `/.well-known/did.json` must reach the app. Moving `DPP_ID_BASE_URL` to another host makes every earlier passport's public data say `"proof": null` until it gets a new version.
- **Answer each model's three questions** (the team, on each model's page): until a model is answered, its drafts can't be published and its published batteries get no status change and no new version. Every existing model is "not answered" after the update.
- **Tick each customer's written authorisation** (the team, Clusters tab, each cluster's row, with the date): a cluster without the tick, every cluster from before the update included, can read but its admins and tokens change nothing.
- **The first passport check** runs a minute after the app starts and then every hour. It finds whatever was already waiting, also from before the update, and marks it; the battery list then names those batteries. The team can press "Check all passports now". Leave `DPP_PASSPORT_CHECK` on.
- **Demo data:** the live site has none (decision 82). Set `ENABLE_DEMO_DATA=false`, press "Clear demo data" once if any is left, and take every "Reset demo data" step out of your routine. A site that keeps a demo for a test on purpose (`ENABLE_DEMO_DATA` on) presses "Reset demo data" once after an update, so the demo is rebuilt under the new rules; the reset stops and changes nothing if a real account, battery or API token uses one of the demo's clusters, and says which.
- **Sign-in keys and the lock:** the first start makes the first key in `dataProtectionKeys`, so everybody is signed out once. Changing the signing key signs everybody out once. The PC and the live site don't share sign-ins even on one database. Ten wrong passwords in 15 minutes from one client address lock that address out of that account for 15 minutes (others still sign in); the proxy settings must pass the client's address on (`TRUSTED_PROXY_NETWORKS`, `TRUSTED_PROXY_HOP_LIMIT`, header `X-Forwarded-For`), or one person guessing locks the account for everyone.
- **Battery IDs:** nothing by hand. The start gives old batteries their `item_key`; if the log names two batteries with the same ID apart from capitals and dashes, the team decides which is right.
- **Real accounts need no step.**
- **Customer (cluster) admins** can set a new password or name only for people they added after the update. For people who existed before, the team sets the password.

## 14. What not to do

- Do not add MongoDB Atlas network access `0.0.0.0/0`.
- Do not upload `.env.local`.
- Do not run reset/seed unless you intentionally want to change database data.
- Do not log in over the temporary HTTP Beanstalk URL.
- Do not create the Beanstalk app in one region and the certificate in another region.

## References

- Elastic Beanstalk .NET Linux platform and `Procfile`: https://docs.aws.amazon.com/elasticbeanstalk/latest/dg/dotnet-linux-platform.html
- Elastic Beanstalk Procfile details: https://docs.aws.amazon.com/elasticbeanstalk/latest/dg/dotnet-linux-procfile.html
- Route 53 alias to Elastic Beanstalk: https://docs.aws.amazon.com/Route53/latest/DeveloperGuide/routing-to-beanstalk-environment.html
- Elastic Beanstalk HTTPS: https://docs.aws.amazon.com/elasticbeanstalk/latest/dg/configuring-https-elb.html
- MongoDB Atlas IP access list: https://www.mongodb.com/docs/atlas/security/ip-access-list/
