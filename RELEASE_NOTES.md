# Changelog
All notable changes to the battery passport data model will be documented in this file.

## new-app-v3.13: the export's month as the manufacturing date (3 Dec 2026)

Tag `new-app-v3.13`, on top of `new-app-v3.12`: a battery made from a battery system's export without a production date takes the export's month as its manufacturing date (#17), as the owner decided on 2 Dec 2026 (package ME). Nothing else changes. Read "Before you update" first.

### Before you update

- **Nothing to configure.** No new setting, no new collection and no new index. **Take the back-up first, as always** (an earlier version must not run on the database afterwards; see `new-app-v3.12`).
- **Batteries made before stay as they are.** Nothing is filled in on its own: a battery without #17 keeps it empty until it is typed or an export is uploaded on its page while it is a draft.

### For the team

- **The export's month as the manufacturing date.** The real exports carry no production date (all zeros), so a battery made from one couldn't publish until #17 was typed. Now, when the export has no production date that can be true (none, unreadable, before 2015-01 or after the export), #17 takes the month of the export's own date (`exportedAt`, in UTC), if that month isn't before 2015-01 or after this month. The export's date may be later than the month the battery was made.
- **It says so.** "Create battery" says "The manufacturing date was taken from the export's date, 2026-11, …", and the upload's notes on the battery's page say the same. It can be corrected on the battery's page before publishing.
- **What wins.** A production date in the export that can be true still wins over the export's month, and a date typed on "Create battery" is kept whatever the export says.
- **Only a draft without #17 is filled,** as before: an upload to a battery that has #17, or to a published battery, never changes it, and no new note is added. Where the export's production date can't be right and nothing fills #17, the note says so as before.

### For customers

- Nothing changed on their pages.

### For readers

- Nothing changed.

## new-app-v3.12: each file stored once (2 Dec 2026)

Tag `new-app-v3.12`, on top of `new-app-v3.11`: the same file named on several rows is stored once (package DD). Nothing else changes; the Excel load checks, loads and publishes as at `new-app-v3.11`. Read "Before you update" first.

### Before you update

- **One new index, no new setting.** The app makes the index `sha256_length` on `dpp_documents` when it starts; nothing has to be run. No new collection. **Take the back-up first, as always** (an earlier version must not run on the database afterwards; see below).
- **Don't run an earlier version on the database afterwards.** An earlier version deletes a stored file without looking at the other records that use it. Update the PC's app and the live site together; the back-up is the way back.
- **Files stored before stay as they are.** Each keeps its own stored file; nothing is moved. A new upload with the same bytes may use one of them.

### For the team

- **The same file is stored once.** A file named on several rows of the Excel (a declaration for every model and batch, for example) is stored once, where `new-app-v3.11` stored one copy per row. A second load, or "Upload a new file" on a page, with the same bytes (same SHA-256 and length) uses the file already stored.
- **Each row keeps its own document:** its own address, title, language, upload time and who may open it. A restricted test report and a public declaration with the same bytes keep their own rules.
- **A stored file is deleted only with the last record that uses it.** Withdrawing an accident report, removing a model or batch, a passport's removal or clearing the demo data never takes a file another record still uses.
- **Two loads at the same moment may still store a file twice.** That only costs space.

### For customers

- Nothing changed on their pages.

### For readers

- Nothing changed. Every document opens at its own address, as before.

## new-app-v3.11: public documents as files, and the proxy's upload limit in the bundle (2 Dec 2026)

Tag `new-app-v3.11`, on top of `new-app-v3.10`: public documents kept in the app (package D5, decision 101), the nginx upload limit in the AWS bundle (package PX), and the documents of `new-app-v3.9` to `new-app-v3.11` (package D6), landed by decision 103 for the go-live on AWS. Read "Before you update" first.

### Before you update

- **Nothing to configure.** No new setting, no new collection and no new index. Public files go into the same bucket as the restricted documents (`dpp_files`), so the usual back-up holds them. **Take the back-up first, as always** (an earlier version can't open a database this one has written to).
- **The bundle sets the proxy's upload limit.** `scripts/publish-elastic-beanstalk.ps1` puts `.platform/nginx/conf.d/upload-limits.conf` into the zip (`client_max_body_size 105M;`). Elastic Beanstalk's nginx allowed only 1 MB, and the Excel load sends up to 100 MB. Make the bundle with this version's script; the runbook's check 16 is the proof on the live site. A rule added in front of the site later (CloudFront, WAF) needs its own limit.
- **Everything of `new-app-v3.9` and `new-app-v3.10` still applies** (the Core workbook with the EU's values loaded right after updating; the four `EU_REGISTRY_` settings all or none; the EU view at a passport's address). The runbook is brought up to this version.
- **Old workbooks load as before.** On a public document row, a cell is a whole web address (https://) or the name of a PDF, PNG or JPEG file (ending in .pdf, .png, .jpg or .jpeg). Any other text (`TBD`, `to follow`, `scania.com`) is still a problem that stops the load, naming the cell, as at `new-app-v3.10`. Every web link in an old workbook loads as before.

### For the team

- **A public document may be a web link or a file** [decision 101]: the symbols, the carbon footprint label, the EU declaration of conformity, the due diligence report and the end-user information. On the model's or batch's page, "Upload a new file" keeps the file in the app and puts its download address in the link. In the Excel, write the file's name on the row and send the file with the workbook.
- **Which files:** a PDF, PNG or JPEG of up to 10 MB. A symbol drawn as SVG stays a web link or is converted to PNG. One load takes at most 40 files; the rest are listed under "Documents still to come" for a second load (a family with every public document as a file can need 41).
- **The load check** shows "File …" for a file and "Web link …" for a link; a changed file marks the row "Changed" and gives each published battery that uses it a new version. A file that is unchanged (same SHA-256) is not stored again.
- **Until a published passport uses a public file, it is the team's** (as for restricted files). The battery page's document check now covers the public files kept in the app too.
- **Downloads are cached for visitors.** A public file a visitor may download is sent with `Cache-Control: public, max-age=3600`, an ETag (the file's SHA-256), 304 for a repeat request and range requests. Restricted files, and the team's reads of a public file that no published passport uses yet, stay `private, no-store`.
- **The document address has the public read limit** (`EXTERNAL_API_READ_RATE_LIMIT_PER_WINDOW`, counted per client address), where it had none.
- **A stored file name keeps only its own name** (what follows the last `/` or `\`); control characters, quotes and `* ? < > | :` become underscores. This also applies to new restricted uploads.

### For customers

- Nothing changed on their pages. The public document fields on the model's and batch's pages are the team's.

### For readers

- **They download the documents from the passport.** A public document kept in the app opens at the app's document address, without signing in, with the file's own type; the passport's data (both formats) carries that address, and the proofs hold. An earlier version of the passport still opens the file it was published with, and so does a passport that a newer one replaced.

## new-app-v3.10: the EU view at the battery's address, QR labels and print (2 Dec 2026)

Tag `new-app-v3.10`, on top of `new-app-v3.9`: the EU view of each passport (package R2, decisions 98 and 99) and the QR labels (package Q1, decision 96), landed by decision 100. Read "Before you update" first.

### Before you update

- **No new setting, no new collection and no new index** (checked in the diff from `new-app-v3.8`). Nothing has to be run.
- **Take the usual back-up, and update the PC's app and the live site together** (every instance on one database runs the same version). From this version, a passport version that is published stores its four EU views in a new field (`EuViews`). The app has no setting that ignores stored fields it doesn't know (the same thing that stopped `new-app-v3.4` after `new-app-v3.5`), so don't count on an earlier version reading a version published by this one: the back-up is the way back.
- **A passport's address answers differently.** `/dpp/<battery ID>`, asked for data, now gives the passport in the EU's battery format, not the app's own. A program that reads the app's own format must use `/dpp/<battery ID>.json` (or `/dpp/<battery ID>/v<n>.json`, or the API). A browser gets the page as before. The Help's public data part has the details.
- **Passports published before this update** have no EU proof (their proof address answers 404 and there is no `Link` header); their EU view is made when it is read. It may lack the EU's new values from `new-app-v3.9` until the battery's next version: load the filled Core workbook right after updating, as `new-app-v3.9` says.
- **Before you print real labels:** check that `DPP_ID_BASE_URL` is the live site's address (a label's code holds the ID's address as it was released), and set each model's serial number format on its page: a release for "Any model" names the model whose format fits.

### For the team

- **The EU view.** Each version published from now on stores four views in the EU's battery format 1.0.0, industrial batteries: the public one and three restricted ones. They are served as stored, apart from the fields that change without a new version (the status, "last update", the cycle counts and the accident text). A later change to how values map, or to a model's cadmium or lead answer, changes only versions published after it [decision 98, 99].
- **The "EU format" card** on a battery's page says whether the passport, as the EU registry reads it, passes the EU's checks, and if not, what it lacks. For a draft it says what the published passport would lack. "It lacks" lists only required values the view doesn't carry; "Sent in part" and "Left out" are allowed by the EU's checks.
- **What the EU view leaves out or sends in part:** lead, cadmium and mercury are not listed as hazardous substances (cadmium and lead have their own symbol value); an internal resistance of 0 ohm or less is a gap; each text goes in the passport's language only (en-GB), a text without it is a gap that names the languages it has, and other languages are named as left out.
- **A detached proof** for the EU public view is made at publication and served at `/dpp/<battery ID>.eu-proof.json` (and `/v<n>.eu-proof.json`), with a `Link` header on the passport's data. It covers the view without `dppStatus` and `lastUpdate`. Both proofs use the app's own canonical form, which is not JCS (RFC 8785); the Help writes it down, and it is a question for the EU's helpdesk.
- **QR codes from the Battery IDs page** [decision 96]. "Export to Excel" has a "QR code" picture in each row and the address as a link; an ID released for any model names the one model whose serial number format fits it. "Print labels", on a release and on All IDs (for the IDs the filters show), makes a sheet to print or save as PDF: A4, three to a row, 45 mm codes with the serial number and model under them, the address in small print and dashed cut lines. Print at 100 %. More than 600 labels come in parts of 600. A test ID gets no label and a voided ID gets no picture. The page is the team's only.

### For customers

- Nothing changed on their pages. The Battery IDs pages, with the labels, are the team's.

### For readers

- **One address, two documents.** A browser gets the page at a battery's address. A program asking for data gets the EU's format there; the app's own format, with the signature inside, is at the address with `.json` added, and in the API. This also holds for a version's address.
- **The EU's DPP Registry**, with its own token, reads the four EU views in one object at the battery's address, and the restricted values of the app's own format at the `.json` addresses. Nobody else gets restricted values.

## new-app-v3.9: the EU's values and the EU registry's token (26 Nov 2026)

Tag `new-app-v3.9`, on top of `new-app-v3.8` (documents only): the EU's data fields (package R1, decision 95) and the EU registry's token at a passport's address (package R3), landed by decision 97. Read "Before you update" first.

### Before you update

- **Load the filled Core workbook right after updating, before any status change.** The EU's format needs values the app didn't hold, and a published battery keeps its version until its records have them (the owner accepted this, decision 95). It also gets no status change meanwhile ("No status change can be made now"). **A new battery needs them too:** a draft can't be published until its model, site and batch hold them, so load the workbook before the first real battery is made. The values are the site's city and country, the batch label (the app makes it once the model has a serial number format and the site a country), the new values the workbook's new rows carry, the test temperatures of each voltage, every critical raw material on the EU's list of 34, and the cadmium or lead symbol if the model answers yes. "Download the empty workbook" gives the new rows; a workbook without them still loads. The load check names each model's batteries that would still keep their version and what they lack; the load still saves the changes.
- **Published passports stay as they are.** Old critical raw material names (for example "Natural graphite") and whole ohms stay valid and show as they were signed. Live values keep working.
- **The EU registry's token check is off until you set four settings:** `EU_REGISTRY_ISSUER`, `EU_REGISTRY_JWKS_URL`, `EU_REGISTRY_AUDIENCE` and `EU_REGISTRY_ORG_ID`. All four or none: Production doesn't start with only some of them, with an address that isn't https, or with a key set that isn't on the issuer's site. The cut-over runbook (section 3, section 2.13 and check 19) has the test and production values and the check. A site that doesn't set them runs as before.
- **Two callers change at a passport's address.** A request with `*/*` or no `Accept` header now gets data, where it got the page (only a request that names `text/html` or `text/*` at least as high as JSON gets the page). A request with an API token (`Authorization: Basic …`) now gets 401, where it got the public part; use no token at a `/dpp/…` address. The Help's API workbench sends the token typed in its field, so leave the field empty there.
- **New package:** `Microsoft.IdentityModel.JsonWebTokens` 8.23.0 (it checks the EU's tokens). No new collection and no new index.
- **Keep `Logging:LogLevel:Microsoft.AspNetCore` at `Warning`** (it is). At Information the framework would write each request's address, and a token sent in the address, into the log.

### For the team

- **The EU's values** [decision 94, 95]:
  - a manufacturing site has a city, an optional region and a country, chosen from the list;
  - a batch has a label, made by the app from the model's serial number format, the site's country and the year (VPC8C05-SWE-2026), or typed (no other batch of the model may have it); once there, the app never changes it;
  - critical raw materials are ticked from the EU's list of 34, kept as the EU's codes; a name typed before that is shown "not on the EU's list" until you choose from the list; a name with a comma stays one name (the workbook sets names apart with ";");
  - each voltage needs the temperatures it was measured at, or it counts as missing ("#64 Minimum voltage is missing (the test temperatures)");
  - internal resistance is in ohms with decimals (45 milliohm is 0.045), a local change to the schema copy recorded in its `NOTICE.md`;
  - the model has the ten end-of-life texts the EU requires (a text may hold a link), the test its idle temperature range comes from, and, if its cadmium or lead is above the limit, the symbol the label shows;
  - texts are kept as language maps, and a text saved on a page goes into the passport's language (en-GB).
- **The load check names who is held back** and what they lack, and a form save that would leave published passports lacking a value they didn't lack is refused, as a removal is: fill the part in too. A value that already lacked it can still be saved.
- **The empty workbook has new rows** (Site, Batches and Models sheets). Loading the same workbook as before changes nothing there.
- **The EU registry's reads** are logged once a day per battery in the team's audit log ("opened the restricted data of battery …", role "EU registry"), never with the token; every read is a line in the app's log. A refused token (401) is logged once a minute per address.

### For customers

- A customer admin's status change on a published battery waits for the team to fill in the new values: the Status section says "No status change can be made now" and names what is missing. Live values, accident reports and hand-overs are not affected.

### For readers

- **The EU's new values go in the passport's data** as E1 to E4 did, and from the first real publish they are part of signed passports [decision 95]. Pages show critical raw materials exactly as the version was signed.
- **A new reader, "EU registry".** The EU's DPP Registry, with its own token, reads a passport's public, shared, authorities' and purchaser values at the passport's data addresses, never stored by a shared cache (`Cache-Control: private, no-store`). A request with any other token, or a token in the address or a cookie, gets 401, never the public part. A token for another organisation, or with the wrong scope, gets 403. Its valid reads don't count against the public read limit.
- **A request asking for data at a passport's address** (`*/*`, no `Accept`, `application/json`, `application/ld+json`) gets data; a browser gets the page. A key set that can't be reached never stalls a read whose key the site already holds.

## new-app-v3.7: one version per Excel load, a limit per person, plainer upload messages (23 Nov 2026)

Tag `new-app-v3.7`, on top of `new-app-v3.6`: the small follow-ups package (decision 90, landed by decision 92). Read "Before you update" first.

### Before you update

- **Nothing has to be done by hand.** There is no new setting, no new collection and no change to stored data; an account that has no password yet keeps working. Take the usual back-up first, and update the PC's app and the live site together (every instance on one database runs the same version).
- **What changed in how the app counts:** the upload limit now counts each logged-in person (see "For the team"), so people sharing one office address no longer share one allowance. The setting is the same: `FILE_UPLOAD_RATE_LIMIT_PER_WINDOW`.

### For the team

- **One passport version per Excel load.** A load gives each published battery it reaches one new version, made after the whole load is saved, with all of the changes (before, one version per saved part). The check says how many published batteries are reached and which parts of the workbook reach them [decision 87, 90].
- **A load that stops part way** leaves each reached battery on its version, with "Saved changes are waiting". The next load publishes it, one new version each: every load also publishes the waiting changes of the published batteries its workbook reaches, and the check names them ("N more published batteries have changes waiting …"). Pressing "Publish the waiting changes" on the battery's page does the same. The hourly check only marks waiting passports; it never publishes.
- **The upload limit is named in megabytes** ("the file is larger than the 10 MB upload limit"), in every message, and an upload over the request limit says so in megabytes too [decision 90].
- **The upload limit counts per person.** A logged-in person has an allowance of their own (by e-mail address); a caller who isn't logged in is counted by address, as before.
- **A real serial can't start with TEST once capitals and dashes are ignored** (`T-EST-1`, `te-st-1`): TEST marks test IDs. This holds at release, creation, swap and when an ID is picked. A real ID released before this update with such a serial is refused when it is used. `TES-1` and `VBC-TEST-1` still release.

### For customers

- Their upload allowance is their own now, and an upload over the limit names it in megabytes. Nothing else changed on their pages.

### For readers

- **For everyone who logs in:** a wrong password costs the same number of password checks whether or not the address has an account or a password yet, so the time a log-in takes tells a guesser nothing. "Forgot password" and its temporary password work as before, also while an account is locked.

## new-app-v3.6: one top bar, where people land, near matches and the "customer" words (20 Nov 2026)

Tag `new-app-v3.6`, on top of `new-app-v3.5`: the navigation package (N1). Read "Before you update" first.

### Before you update

- **Nothing has to be done by hand.** There is no new setting, no new collection and no change to stored data.
- **Names changed on the pages:** a customer's people now read "customer" where they read "cluster" (the API keeps "cluster"), "Log in" and "Log out" replace "Sign in", "Login" and "Logout", and the team's page is "Admin". Update any instructions or screenshots you hand out. The test documents and the Help already say so.
- **Over a rate limit,** a person on a page now gets a short sentence instead of bare JSON; the API and the `.json` addresses keep `{"error": "Too many requests."}` with 429. An unknown address shows the app's "Page not found" page. The cut-over runbook (section 3 and check 18) has both.

### For the team

- **"To do" is the team's start page.** After logging in the team lands on "To do": drafts with missing values, saved changes not yet public, hand-overs waiting, battery IDs running low, uploads with refused values and batteries not yet in the EU registry. Each line opens the place to do it. A box that is at its limit says so ("200+").
- **One top bar** on every page: the app's name, To do, Admin, Registry and Help, and the account as a name that opens a menu (e-mail, role, "Your account", light or dark mode, "Log out"). The footer's second menu is gone.
- **One name per thing:** Battery Passport, Registry, Admin, Help, API reference (inside the Help), Your account, Log in and Log out.
- The team's own pages keep "cluster" (the Clusters tab, cluster tokens); only the pages customers and readers see say "customer".
- **The home search finds a passport whatever the capitals,** and offers near matches when nothing matches exactly (see "For readers").
- **The home page's sample** opens DEMO-C7M-0001, and there is none while the demo is off.

### For customers

- **Where you land.** A customer's admin lands on the Registry, with "Your customer ID" at the top (and a button that copies it) and the "Waiting for you" card. Admin opens on their batteries, with Users and API tokens in its tabs and the customer ID at its top as well. A hand-over asks the receiving customer for that ID.
- **Every other reader lands on the Registry.**
- **The words:** "Customer admin" and "Customer user" in the account menu, "customer" in the lists, messages and the battery's history. The recycling role reads "Legitimate interest: recycling and training".
- On another customer's battery, the public page says it belongs to another customer and shows its public data, instead of telling the person to log in with another account. A customer's person on another customer's battery reads "This battery belongs to another customer; you see its public data."

### For readers

- **Near matches on the home search.** When nothing matches exactly, the page offers "Did you mean" with at most three passports. Not logged in, it offers the serial numbers that start with what was typed (letters and digits only, from three characters). Logged in, it also finds part of any battery ID, passport ID or serial number among the batteries the Registry lists for that reader. The matches are worked out inside the search and handed to the page once, so the page address alone offers nothing.
- **A visitor's Help leaves out the Battery tag** a visitor never sees.
- **An address that leads nowhere** shows "Page not found" with the home search (status 404); under `/api` and for files the answer stays a plain 404. A page that fails says "Something went wrong" with no detail; an API call that fails answers `{"error": …}` with 500.
- **The home search and the home page with a search text** share the public read limit (`EXTERNAL_API_READ_RATE_LIMIT_PER_WINDOW` per `RATE_LIMIT_WINDOW_SECONDS`, per address). Over it a page says "Too many searches from your address. Try again in a minute." A search that finds nothing uses two of the allowance.

## new-app-v3.5, the go-live version: first account, no demo, Excel load, serial numbers, hardening (16 Nov 2026)

Tag `new-app-v3.5`, on top of `new-app-v3.4`: the platform, hardening, serial number and product data loading packages. Read "Before you update" first.

### Before you update

- **Every instance on one database runs the same version, and a back-up is the only way back.** `new-app-v3.5` stores a battery ID key on each battery the first time it starts on a database; after that `new-app-v3.4` can't use it (its battery list comes up empty, with "Element 'ItemKey' does not match any field"). The PC's app and the live site share the database, so update both.
- **If the database has a family copied from the demo:** the first Excel load updates the family, the site and the operator by name, makes the models and batches of the workbook and leaves the copied model and its batch as they were. Remove that model on its page afterwards.
- **Back up the database.** Same as for `new-app-v3.4`: the earlier version can't open a database this version has written to [decision 62]. Note which back-up it is.
- **Nothing to do by hand for the battery ID key.** The start gives old batteries their key itself. If the log names two batteries with the same ID apart from capitals and dashes, the team decides which is right.
- **Everybody is signed out once** after the update: the sign-in keys now live in the database [decision 84]. Changing the signing key later does it again, and breaks forms that are open at that moment.
- **What v3.4 asked still applies:** the three answers of each model and the tick of each customer's written authorisation (until then its admins and tokens only read).
- **New settings:** `FIRST_TEAM_ACCOUNT_EMAIL` (only for an empty database), and `ENABLE_DEMO_DATA=false` on the live site and on the owner's PC. `HEALTH_DIAGNOSTICS=true` now stops the start in Production. A proxy in front of the app must allow 100 MB for `/admin/product-data-load`. The cut-over runbook has them all.
- **The sign-in keys are in the database, encrypted** with a secret made from the signing key (collection `dataProtectionKeys`). A copy of the database without the signing key carries no usable sign-in keys; keep the signing key out of back-ups. Each environment (the live site, the owner's PC) has its own keys, so the PC's sign-ins don't work on the live site and the other way round, even on one database. Keys an earlier version stored unencrypted are never used in Production; the start log counts them and they can be deleted [decision 84].
- **The proxy must pass the client's address on** (`X-Forwarded-For`, with `TRUSTED_PROXY_NETWORKS` and `TRUSTED_PROXY_HOP_LIMIT` right): the sign-in lock counts per client address. The cut-over runbook, check 17, tests it. On a new database start one instance before adding a second.

### For the team

- **Load product data from Excel.** On Battery families, "Load product data from Excel" takes the filled workbook and its files, checks them (every problem by sheet, row and column, nothing saved), then loads all or nothing. A second load updates; a document you don't have yet is listed under "Documents still to come" [decision 83, 87].
- **Small letters in serial numbers.** `VPC8C05s-00001` and `VPC8C05S-00001` are the same serial number; it is kept as released, and the battery ID, the passport ID and the QR code carry the small letter. An address typed in other capitals opens the same passport [decision 80].
- **A serial number format per model** (for example `VPC8C05-#####`), set on the model's page. Releasing IDs, creating a battery and swapping an ID refuse a serial that doesn't fit and name the format [decision 81]. The Excel load carries the format too: the check shows the old and the new format and how many batteries don't fit; `none` removes it; a later model never takes the first model's format [decision 83].
- **The Excel check says more.** Two columns with the same heading, and a filled column without a heading, are problems. A value a later model takes over from the first model is marked "taken from Core800" (an empty recycled-content share takes the first model's: write `none` when that model has none). A workbook has one batch per model. Before Load, "Published passports change" says how many published batteries the load reaches and how many new versions each gets; a load that stops part way leaves them on a partly updated version until you load again [decision 87].
- **A released ID that another battery's ID matches** (apart from capitals and dashes) stays Available but can't be used; the app says so and names the battery: void it with a reason and use another [decision 86].
- **One rule for battery IDs:** two batteries never have IDs that differ only in capitals or dashes, at release, creation, swap and new passports; the database enforces it. A draft's serial number is checked whenever its text changes [decision 86].
- **No demo families on the live site.** The demo is switched off, "Reset demo data" is gone there, and trial batteries are made with test IDs on the real families. "Clear demo data" stays and says what else goes (test IDs, test batteries) [decision 82].
- **The first team account** of an empty database is made from `FIRST_TEAM_ACCOUNT_EMAIL`; the person sets a password with "Forgot password", so the address must be one that takes (the same e-mail rule); an address it refuses makes no account and the log says why. It counts the team the way the team pages do [decision 78, 84].
- **Sign-in lock:** ten wrong passwords in 15 minutes from one network lock that network out of that account for 15 minutes; the account's owner still signs in from anywhere else. After 50 wrong from all networks together, the account takes a password only from a network that signed in to it before, for 15 minutes. "Forgot password" always works, and its temporary password is never refused by a lock; a new password unlocks the account at once. Every refusal says the same words. Look-alike spellings of an address count against the real account. Addresses with a line break, an invisible or direction-changing character or other odd characters are refused when set [decision 85].
- **Cluster tokens** are "Read" or "Read + write" only. Older tokens with more rights stay and are listed with what they can still do; "Replace" gives a new token and switches the old one off. "Read + write" saves republish a published battery, as the team's own save does. Deleting a cluster deletes its tokens, narrows tokens that had others and cancels waiting hand-overs. A token for a cluster that no longer exists is refused [decision 85].
- **The audit log** has a filter "Restricted data opened". The registry list now logs one line per reader and day too, and the detail page and the accident reports each get their own line [decision 85].
- A "measured at" time more than five minutes ahead is refused everywhere. The team's and the cluster admin's form sends the time with your browser's offset; the API, an upload file and a battery-system export read a time without an offset as UTC and one with an offset as written. The server's own time zone is never used [decision 85].

### For cluster admins

- Cluster tokens: see above. A cluster must exist before people are added to it.

### For readers

- **A use notice** sits next to restricted data (shared with you for your role; don't pass it on or keep it longer than you need it). Your first opening of a battery's restricted data each day is logged by the team's audit log, without the values. The battery's own team and cluster admins see no notice [decision 85].
- A control character in an address is never a passport (it was an error page).
- **The registry list** shows the use notice to readers who see battery statuses that aren't their own data [decision 85].

### Under the hood

- **The third-party files under `web/wwwroot/lib`** are checked out byte for byte (`.gitattributes`), so Bootstrap's hash is the same on every checkout. Nothing to do.
- **Security headers** on every response (content security policy, nosniff, referrer policy, frame options); Bootstrap is served from the app, so no page loads a script or style from another site [decision 84].
- **Sign-in cookies and open forms survive a restart** (keys in the database).
- Health diagnostics can't be switched on in Production.
- New collections: `dataProtectionKeys`, `signInAttempts`, `restrictedReads`; a unique index `item_key` on the batteries.

## Wave 2: the values a passport must have, the signature, public data, authorisation and removal (11 to 13 Nov 2026)

Fixes from the review of the app on tag `new-app-v3.2`, on top of `new-app-v3.3.1`. The finding IDs are in brackets. Read "Before you update" first.

### Before you update

- **Back up the database.** The earlier version can't open a database this version has written to once a model is answered, a passport is published or a copy is made (it answers 500). Only the back-up goes back [decision 62].
- **Production needs its signing key and its two addresses.** The app doesn't start without `BATTERY_PASS_SIGNING_PRIVATE_KEY_BASE64`, or when `APP_BASE_URL` or `DPP_ID_BASE_URL` isn't a whole `http://` or `https://` address, or when the two aren't the same site [R23, D18].
- **Every model is "not answered" after the update.** Until the team answers a model's three questions, its drafts can't be published and its published batteries get no status change and no new version [R01].
- **No cluster is authorised after the update.** The team ticks each customer's written authorisation; until then its admins and tokens read only [R20].
- `/.well-known/did.json` must reach the app. New settings: `BATTERY_PASS_SIGNING_TRUSTED_PUBLIC_KEYS` and `DPP_PASSPORT_CHECK`. The two `BATTERY_PASS_SIGNING_ISSUER` and `…_VERIFICATION_METHOD` settings are gone.

### For the team

- **Three questions per model** (commercial warranty, cycling use, cadmium or lead above the limit): a "yes" makes the matching values needed before publishing. This reverses the earlier rule that conditional values never block [R01].
- **The rated capacity (#57) is needed before publishing**, although the official list says "not by February 2027" [R22].
- **A status change needs a passport that can publish**, Waste included. The Status section says so before anything is typed, and names who can add what is missing [R01].
- **Saved changes that wait:** a published battery whose saved data differs from its public passport says "Saved changes are waiting", on its page and on the battery list. Adding what is missing publishes the change by itself; "Publish the waiting changes" does it when nothing is in the way. Every saving message says which passports got a new version and which kept theirs [R01].
- **"Check all passports now"**, and a check shortly after start and every hour: it compares every published battery with its passport, puts the waiting marks right and archives all but the newest active version. It never publishes [R01].
- **A new battery can take the battery system's export:** its state of charge and cycles become the first values, and the temperature is typed. The export's production date counts only when it can be true [R09].
- **The warranty** is typed as years (1 to 100) or months (1 to 1200), also in the official form (P3Y6M shows as 42 months); a missing one is added, once, with "Correct the values". Languages are shown by name [W05].
- **The signature's issuer is the passport's own web address** (`did:web:` plus the battery IDs' host). The site publishes its public keys at `/.well-known/did.json`. "Verified" also means the key is trusted; "Not verified" says why. Earlier public keys are listed in `BATTERY_PASS_SIGNING_TRUSTED_PUBLIC_KEYS` before a key is changed [R23].
- **Written authorisation:** a dated tick per cluster on the Clusters tab. Without it a cluster's admins and tokens read but change nothing, and a hand-over is accepted only when both clusters are authorised [R20].
- **The EU registry record:** a published real battery's page has an "EU registry" section for the day and the registration ID; the battery list says how many aren't recorded yet and gives them as a CSV [R02].
- **Removing a passport:** after a battery is recycled or exported, the team can remove its passport (with its earlier passports) by typing its ID. Everything is deleted except a marker for its IDs and one audit entry; a removal that stops half way is finished from the marker. The addresses answer 410 "This battery's passport no longer exists. It was removed after the battery was recycled or exported." The IDs are never used again [R08].
- Production refuses a passport address that isn't a whole http(s) address, and two addresses that are different sites [D18].

### For cluster admins

- A cluster changes passport data only once the team has recorded its written authorisation; until then the battery page says so and offers no forms. Declining or cancelling a hand-over still works; accepting needs both clusters' authorisation [R20].
- When a passport can't get a new version yet, the Status section says "No status change can be made now" and names what is missing, such as "until you add #83 … under Live values". Adding it publishes the waiting change [R01].
- The warranty is shown and typed as years or months [W05].

### For readers

- **The public part of a published passport is also given as data,** without a token: `/dpp/{ID}.json`, or the address with `Accept: application/json`, with its own signature over the public part. The Help says how to check it from outside [R07].
- **Notified bodies see the model's restricted data** (#43, #45 to #48), as the Regulation says [R05].
- A passport whose signature can't be read or is missing says "Not verified" and still opens. The APIs say why in `signatureReason` [R23].
- The API's upload answer says, for each published battery, what its passport got (`passport.outcome`: "new version", "nothing changed" or "held back"). A removed battery answers 410 on every route [R01, R08].

## new-app-v3.3.1: for the first real cycle (12 Nov 2026)

The owner's Monday package: real product data from the demo, test IDs, and the whole addresses.

### For the team

- **"Copy as real product data"** on a demo family makes a real copy of its models, batches and documents (and of the sites they use); "Copy as real" does the same for a demo site or operator. The demo data stays as it is. A copy runs to its end, one at a time, and undoes itself if it fails part way [decision 66].
- **Test IDs:** "Release new IDs" can release IDs that contain TEST. They are for any model, aren't counted, can be used on demo or real product data, and go when the demo data is reset or cleared [decision 67].
- **A real battery doesn't publish the demo's example values.** The copy keeps the demo's example texts and files until you replace them; the pages list them, and the first publication of a battery with a real ID is blocked while its passport holds one (a test ID isn't). A real battery can't belong to a demo customer [decision 70].
- **Two plainer messages:** a file that can't be saved says why and what to do, as the card's main message; a real ID on demo product data is refused in a sentence that names what is demo and the way out [decision 69].

### For cluster admins

- A real battery can't be handed to a demo customer, and the customer pickers mark demo customers [decision 70].

### For readers

- **The passport ID and the battery ID are shown as their whole address,** website included, on the public and detailed pages and the battery pages. Selecting the text and copying gives the address whole [decision 68].

## Wave 1: security fixes (10 Nov 2026)

Fixes from the review of the app on tag `new-app-v3.2`. The finding IDs are in brackets.

### For the team

- A cluster admin can no longer take over an account. "Add user" with an address that already has an account only adds it to their cluster; they change a name or password only for people who are in their clusters alone, have no role across the app and were made by a cluster admin of theirs [R19, S04, S08].
- The team's "Add user" refuses an address that has an account: change it from its row. Giving an account a role across the app needs a new password in the same step. Nobody can lower or delete their own account, and the last team account can't be lowered or deleted [R19, S04].
- A membership is a cluster user or a cluster admin, nothing else [S08].
- A new password has at least 12 characters. The account page asks for the current password before it changes the password or the e-mail [S06].
- An e-mail address is the same whatever its capitals [U28].
- Deleting an account, lowering it, removing it from a cluster or changing its password ends its open sessions on their next page [S02].
- The fallback admin has no password in the code any more. In Production the app doesn't start with it switched on; elsewhere it works only with a password set in the environment [R21].
- The team can withdraw an accident report with a reason. Its file is deleted; the audit log keeps who, when, why and the file's name [S07].
- The team can undo a waste, with a reason: the battery goes back to the status of the version before [R10].
- Demo data can be switched off with `ENABLE_DEMO_DATA` (off in Production unless set). A real battery ID can't be created or first published on demo product data, and an ID can only be swapped for one of the same kind [R03, U16].
- File actions (accident reports, "Check the file") share the upload rate limit [S07].
- Only http and https addresses become links [S01]. The accident link (#92) belongs to the app and can't be set by a file; "Check the file" shows a current value only to a sender who may see it [S03, S05].

### For cluster admins

- "Add user" with an address that already has an account only adds the person to your cluster; their name and password stay as they are. For people outside your clusters the page says "You can't change this person's account here. Ask the Scania team." [R19]
- The x beside a cluster asks first, then removes the person, and says so afterwards [U29].
- "Waste" asks a second question, because only the team can undo it [R10].
- The account page says "Your name", "Your e-mail" and "Current password", and a cluster user's role reads "Cluster member" [W04, S06].

### For readers

- Market surveillance marks a passport invalid with a button in the Purchaser card, then a confirm step [U11].
- A signed-in reader who opens the login address goes to their start page, and the login page says how to get an account [U31, U03].
- Demo accounts and demo tokens reach only demo batteries; on any other battery they see what a visitor sees [R03, U16].

## Battery ID and passport snapshots

- Added first-class Battery IDs and Passport IDs.
- Moved management, registry, QR, telemetry, and external battery API routes to Battery ID.
- Kept passports as immutable non-telemetry snapshots with historical/latest state.
- Renamed user-facing Battery version to Battery Model.

## [1.2.0] - 2025-10-23
 - Lincense consistently updated to Creative Commons Attribution 4.0 International (CC-BY-4.0) license. See the [LICENSE](https://creativecommons.org/licenses/by/4.0/legalcode) file for more details. 

## [1.2.0] - 2025-01-14
### Updated
- Updated battery passport data model according to: 
  - ### DIN DKE Spec 99100:2025-02 "Requirements for data attributes of the battery passport"
- Link to the DIN Spec: https://www.dinmedia.de/en/technical-rule/din-dke-spec-99100/385692321
  

## [1.0.0] - 2024-05-28
### New
- Initial battery passport data model




