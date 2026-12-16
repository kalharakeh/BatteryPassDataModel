# QA Tester Pack

The starting point for anyone testing the battery passport app without knowing the project. It covers the new app (DPP V3): one passport per battery, built from the V3 attribute list, with a reader's role deciding what they see.

Keep these open while testing:

- `docs/end-user-testing-guide.md`: the step-by-step script per role.
- `docs/sample-cluster-test-accounts.md`: the demo accounts, clusters and batteries.
- `/help` in the app: each role's own help, including "Statuses" (the two badges).
- `/help/api` in the app: every API call, with a workbench to try one.

## Quick start

**Two kinds of site.** A *test site* (a developer's machine or a rehearsal site) has the demo switched on: the demo accounts, clusters and batteries below exist, and this quick start applies. The *live site* and the owner's own PC have the demo switched off (`ENABLE_DEMO_DATA=false`, decision 82): their database holds real product data only, there is no "Reset demo data" and there are no demo accounts. Test those with the team's own account and the part "The go-live version: live site, no demo data" below. Never press "Reset demo data" on a site that has real data.

1. Open the app link provided by the project owner in a browser.
2. **The known start:** a team member logs in (the team lands on "To do"), opens Admin, then the Clusters tab, and at its end presses **Reset demo data**.
   - This makes the demo clusters, accounts, batteries and API tokens again.
   - The tokens' values are shown once, in the window that follows. Copy them then: they are never shown again and never written here.
3. **Passwords:** the demo accounts share one password, which the project owner gives you. It is set on the server (`DEMO_USERS_PASSWORD`) and never written in this pack or in the app. The team's own account has its own password. A test site's fallback admin works only if the person who runs the site has set a password for it. Where the demo is switched off (`ENABLE_DEMO_DATA`), there is no Reset demo data and the demo accounts can't log in: ask the project owner for a site where it is on.
4. **One browser:** test in one browser window. Log out and in as each account in turn: some faults only show when the same browser changes accounts.
5. **Every element fully visible:** on every page and in every window, scroll each choice, field and button into view and check it is fully shown, not under a bar or cut. Reaching the last button isn't enough.

## Tester accounts

| Who | Account | Customer (cluster) | What to check |
|---|---|---|---|
| Team | the team's own account (from the project owner) | all | Lands on "To do" after logging in. Product data (the model's three questions, "Copy as real product data"), releasing battery IDs (test IDs too), creating and publishing batteries, every battery page, marking and removing passports, the EU registry record, "Check all passports now", each cluster's written authorisation, demo data, tokens |
| Customer admin | `demo.north.admin@example.test` | demo-north | Their batteries' pages: live values, accident reports, status changes (a repair isn't one), Waste (which asks a second question), hand-overs, uploads; their users and tokens (adding an address that already has an account only adds it to their customer). All of it works only while the Scania team has recorded the cluster's written authorisation (below). Lands on Admin, Batteries, their one battery list (no Registry): their customer ID, DEMO-CORE-0001 waiting to be accepted, and the batteries of customers they are only a user or a guest of, with the use notice. Users and API tokens are beside it, and `/registry` leads there. |
| Customer user | `demo.north.user@example.test` | demo-north | Their batteries in the Registry and on the detail page, read only. On "Your account" the role reads "Customer user". |
| Other customer admin | `demo.south.admin@example.test`, `demo.fleet.admin@example.test` | demo-south, demo-fleet | They see demo-north's batteries as the public does; demo-north's admin's "Waiting for you" from demo-fleet |
| Other customer users | `demo.south.user@example.test`, `demo.fleet.user@example.test` | demo-south, demo-fleet | As above, read only |
| Market surveillance | `demo.msa@example.test` | — | Every published passport, every section, "Mark as invalid…" (a button on the "Condition and use" tab, then a confirm step) |
| Notified body | `demo.notified-body@example.test` | — | Public, shared (#43, #45 to #48) and authorities' values |
| Commission | `demo.commission@example.test` | — | Public, shared and authorities' values; no purchaser values |
| Repair, repurposing, remanufacturing | `demo.repair@example.test` | — | Public and the shared values #43, #45–#48 |
| Recycling, battery treatment | `demo.recycling@example.test` | — | Public and #43, #45, #48 |
| Authorised treatment, WEEE | `demo.treatment@example.test` | — | Public and #48 |
| Anyone | not logged in | — | The public page only; the log-in page says "No account yet? Ask your contact at Scania." |

Every logged-in account has "Your account" in the account menu (the person's name at the right of the top bar), with "Your name", "Your e-mail", "Your role" and, to change the password or the e-mail, "Current password". A new password has at least 12 characters.

**The top bar** is one bar on every page: the app's name, the links, and the account menu under the person's name (e-mail, role and, for a customer's people, their customers; the links on a phone; "Your account"; light or dark mode; "Log out"). The team sees To do, Admin, Registry, Help; a customer's admin Admin and Help; every other reader Registry, Help; a visitor Help and "Log in". The Admin link shows how many hand-overs wait for a customer's admin. The first Tab stop on every page is "Skip to content".

## Demo batteries

| Battery | Cluster | What it shows |
|---|---|---|
| DEMO-C7M-0001 | demo-north | Published, several versions, status Original, an accident report, live values with a week of history, 7 modules, two earlier uploads |
| DEMO-C7M-0002 | demo-north | A draft that is ready to publish: the publication checks pass |
| DEMO-C7M-0003 | demo-north | Marked invalid by market surveillance ("Demo: wrong carbon footprint figures") |
| DEMO-C13M-0001 | demo-south | Repurposed, then remanufactured: three linked passports, the two older inactive |
| DEMO-C13M-0002 | demo-south | A draft with one value missing (#17): the publication checks |
| DEMO-CORE-0001 | demo-fleet | Published, an accident report, handed over to demo-north and waiting |
| DEMO-CORE-0002 | demo-fleet | A draft |
| DEMO-CORE-0003 | demo-fleet | Waste, marked for deletion |

The demo models are answered: Compact 7M, Compact 13M and Core say yes to cycling use and to cadmium or lead; Compact 7M says yes to the commercial warranty, the other two say no (so DEMO-C13M-0002 and DEMO-CORE-0002 each miss only #17). The reset also records the written authorisation of the three demo clusters.

The demo batteries come from a release with the reference "Demo", on the Battery IDs tab, with four spare IDs (DEMO-SPARE-0001 to DEMO-SPARE-0004) for trying the create picker and "Change its battery ID…". With the three ID settings set (`DPP_ID_AGENCY`, `DPP_ID_COMPANY`, `DPP_ID_BASE_URL`), their IDs are marked TEST after the DUNS, such as `UN778474481-TEST-DEMO-C7M-0001`. Without them they are test IDs starting with `urn:x-battery-pass:TEST-`. Either way the pages show a "Test passport" tag.

## Scenario matrix

What each reader should get. ✓ = allowed or shown, – = not shown or refused. "Own" means the battery is in the reader's customer (cluster).

| Reader | Public page | Detail page | "Condition and use" tab | "Dismantling and safety" tab | "Test reports" tab | "Live values" tab | Registry lists | Battery page (manage) | Mark as invalid | Battery IDs tab |
|---|---|---|---|---|---|---|---|---|---|---|
| Anyone, not logged in | ✓ | – (log in) | – | – | – | – | – | – | – | – (log in) |
| Customer user, own battery | ✓ | ✓ | ✓ | ✓ | – | ✓ | own customer's | – | – | – (Not allowed) |
| Customer admin, own battery | ✓ | ✓ | ✓ | ✓ | – | ✓ | Admin, Batteries: own customer's | ✓ | – | – (Not allowed) |
| Customer user or admin, other customer's battery | ✓ | public only | – | – | – | – | own customer's | – (refused) | – | – (Not allowed) |
| Team | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | every battery (Batteries tab) | ✓ | ✓ (and undo) | ✓ |
| Market surveillance | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | every published | – | ✓ | – (Not allowed) |
| Notified body | ✓ | ✓ | – | ✓ | ✓ | – | every published | – | – | – (Not allowed) |
| Commission | ✓ | ✓ | – | ✓ | ✓ | – | every published | – | – | – (Not allowed) |
| Repair | ✓ | ✓ | – | #43, #45–#48 | – | – | every published | – | – | – (Not allowed) |
| Recycling | ✓ | ✓ | – | #43, #45, #48 | – | – | every published | – | – | – (Not allowed) |
| Treatment | ✓ | ✓ | – | #48 | – | – | every published | – | – | – (Not allowed) |

There is no Modules tab for anyone: the header shows the module count, and a battery's modules are listed on its battery page. The other tabs of the detail page are the public sections, "This passport" first. Beside every changing value a short date shows; its ⓘ (on hover, or on the tab) says when and how the value got in, and gives its number in the EU's long list (for example #79).

Scanning a released ID whose passport isn't published yet shows "Not published yet" to everyone, with no battery data; a voided ID shows "Not available".

**Battery page actions** (team and the battery's customer admins, on an active passport):

| Action | Team | Own customer admin |
|---|---|---|
| Live values, Accident reports ("Add a report"), Upload a file | ✓ | ✓ |
| Change status: Prepared for re-use and placed on the market again, Remanufactured, Repurposed (no "Repaired": a repair isn't a status change) | ✓ | ✓ |
| Change status: Waste (a customer admin is asked a second question, "Yes, it is waste") | ✓ | ✓ |
| Change status: Undo the waste, with a reason (the battery goes back to the status of the version before) | ✓ | – |
| Change status: Correct the values (a mistyped value, or a value that changed after a repair; the status stays) | ✓ | – |
| Accident reports: Withdraw…, with a reason and a confirm step | ✓ | – |
| Hand over… / Accept or Decline on "Waiting for you" | moves directly, or cancels a waiting one | ✓ |
| Mark as invalid or for deletion… (reason, then a confirm step), and Undo | ✓ | – |
| Edit product data, create and publish batteries | ✓ | – |
| Release, export and void battery IDs; Change its battery ID… on a draft | ✓ | – |

**Demo accounts on a battery that isn't demo:** a battery is inside the demo only when it, its batch, model and operator are demo and its cluster is a demo cluster or none. On any other battery, every demo account (customer admin, customer user, market surveillance and the rest) gets the visitor's page and no actions. This includes a demo-numbered battery the team made on real product data (allowed, to try things out). A demo token gets, for anything outside the demo, the same answer as for an ID that doesn't exist.

**Reset demo data** stops and changes nothing when a real account, battery or API token uses one of the demo's clusters; the red message names the cluster. Demo accounts that a demo admin added or made never stop it. The reset signs out every open demo session: log in again afterwards.

**Account actions** (Users pages; "Own customer admin" is a customer admin acting on people in their own clusters):

| Action | Team | Own customer admin |
|---|---|---|
| Add a new address | ✓ | ✓ (into their cluster) |
| Add an address that already has an account | – (refused: "change it from its row") | adds the membership only; the name and password stay as they are |
| Change a name or password | ✓ | only people who are with their customers alone, have no role across the app and were made by a customer admin of theirs; anyone else: "You can't change this person's account here. Ask the Scania team." |
| Give an account access across the app | ✓, with a new password in the same step | – |
| Lower or delete your own account, or the last team account | – | – |
| Use the fallback admin's address (outside Production only; in Production there is no fallback admin) | ✓ | – |
| Remove from a cluster (the x, which asks first) | ✓ | their customers |
| A membership's role | customer user or customer admin, nothing else | the same |

A new password has at least 12 characters. Deleting an account, lowering it, removing it from a cluster or changing its password ends its open sessions on their next page. E-mail addresses are the same whatever their capitals.

**Written authorisation** (a tick per cluster, on the Clusters tab, opened row, "Written authorisation"; the row's tag says "Authorised 3 Nov 2026" or "Not authorised"):

| Cluster | A customer admin or token |
|---|---|
| Authorised | changes passport data as in the table above |
| Not authorised (new, or from before the update) | reads everything; the battery page says so and offers no windows (Change status and Hand over are disabled); a post sent anyway changes nothing and gives the same line; a read-and-write token gets 403 with the line; the upload section isn't offered |
| Either | declining or cancelling a hand-over works; accepting needs both clusters authorised |

The team and market surveillance never need it. The reset ticks the demo clusters; "Take the authorisation away" is kept through a reset.

**The model's three questions** (the model's page: "Three questions about model …"): commercial warranty, cycling use, cadmium or lead above the limit; each is Yes or No, and "Not answered yet" until answered. A new model, and a copy of one, starts unanswered, and so does every model from before the update. While any is unanswered:
- the model and its batteries say "Questions to answer" (never "Complete");
- its drafts can't be published, and its published batteries get no status change (Waste and the rest) and no new version; the Status section says "No status change can be made now: …" first, naming what is missing and who adds it (a customer admin: "until you add #83 … under Live values"; values only the team can type: "Ask the Scania team"). "Change status" isn't offered. Live values, accident reports, marks and hand-overs still work;
- a "yes" makes values needed (warranty #19; cycling #71, #72, #74, #82 to #85; cadmium or lead #24); a "no" says "Not needed: this model isn't made for …". Saving a "yes" that a published battery lacks the values for asks first ("Save the answers anyway").
The rated capacity (#57) is needed before publishing. The warranty is a whole number of years (1 to 100) or months (1 to 1200), typed as a number and a unit, or as the official form (P3Y6M shows as 42 months); 0, a unit other than years or months, and other alphabets' digits are refused with "The warranty must be a whole number of years (1 to 100) or months (1 to 1200).". A battery published without a warranty gets one, once, with Change status, "Correct the values" (the team only); after that it is fixed.

**Saved changes that wait** (a published battery whose saved data differs from its public passport because something is missing): the battery's overview says "Saved changes are waiting: the public passport still shows version N" and lists what is missing; the team's battery list says "Saved changes are waiting on N published batteries: …" (a search never hides it). Adding what is missing publishes the change by itself ("Version N of the passport is published, with the saved changes that were waiting"); "Publish the waiting changes" (team) does it when nothing is in the way; every saving message says which passports got a new version and which kept theirs, and why. "Check all passports now" (battery list, team only) and an hourly check, which first runs a minute after the app starts, compare every published battery with its passport, put the marks right, archive extra active versions, and never publish; the line reads "Checked N published batteries: X now marked as waiting, Y no longer, Z old versions archived." or "…: nothing to put right.". A press during a run says "A check is already running…".

**The signature.** Each passport version is signed when published. The pages and the APIs say "Verified" only when the data matches its signature and the key is one the site knows. "Not verified" gives the reason: "The data doesn't match its signature.", "Signed with a key this site doesn't know.", "Not signed." or "The signature can't be read." (a damaged or missing proof never gives an error page). On the team's battery page only, under the unknown-key reason, a line says to list the earlier public key in `BATTERY_PASS_SIGNING_TRUSTED_PUBLIC_KEYS`. The issuer is `did:web:` plus the website of the battery IDs, and `/.well-known/did.json` (no log-in) lists the site's public keys.

**The public part as data** (no log-in, no token). A passport's address, `/dpp/{ID}` (and `/dpp/{ID}/v2`), gives the page only to a request that names `text/html` or `text/*` and wants it at least as much as JSON, as a browser does. `application/json`, `application/json, */*`, `application/ld+json`, `*/*` and no Accept header at all get data. Two formats:
- **The EU's format** at the address itself (`/dpp/{ID}` asked for data): a document with `contentSpecificationIds`, no `dppHeader` and no `proof`. Its signature is at `/dpp/{ID}.eu-proof.json` (and `/dpp/{ID}/v2.eu-proof.json`) and the answer's `Link` header names it; the proof's `hash` is the SHA-256 of the EU view without `dppStatus` and `lastUpdate`. A passport published before the views were stored has no `Link`, and its proof address answers 404.
- **The app's own format** at `/dpp/{ID}.json` and `/dpp/{ID}/v2.json`: `dppHeader` and a `proof`. It holds exactly what the public page shows (no #13, no battery status, no restricted values), and the `proof` is `null` when no signature holds for the data as served (for an older passport, after a key change until the earlier key is trusted, or after the site's address changed). The proof can be checked from outside as the Help says.

Answers are never cached. A passport that isn't published answers 404 with `{"error": …}`. The data addresses (both formats and the EU proofs) have a read limit by caller's address (429 over it) that doesn't touch the page. **The EU registry's token** (only on a site with the four `EU_REGISTRY_` settings): with a valid token the same addresses give the restricted values too, with `Cache-Control: private, no-store`; any other token, or a token in the address or a cookie, gets 401, never the public part; an API token (`/api`) at a `/dpp/…` address gets 401 too.

**A removed passport.** The team removes the passport of a recycled battery (marked for deletion first): "Remove the passport…", the window lists the earlier passports that go too, and asks for the battery's ID (either form, any capitals; a serial number or pack ID is refused: "Not removed: type the battery's ID exactly as it is shown, to confirm."). Afterwards every address (public page, detailed page, versions, the data routes with and without `.json` and the EU proofs, `/api/passports/{id}` and `/verify`, the accident page, the external API) answers **410** with "This battery's passport no longer exists. It was removed after the battery was recycled or exported."; the battery is gone from the list, its ID can't be created or released again, and the audit log has one entry. A removal that stopped half way shows "Finish removing" on the battery's page, and the check finishes it. "Reset demo data" brings a removed demo battery back.

**The EU registry** (team only, a published real battery, outside the demo): an "EU registry" section says "Not recorded yet" until a day (not in the future) and a registration ID are recorded; the battery list says "N published batteries are not yet in the EU registry" with a link that narrows the list and the EU's upload file (JSON, 50 batteries a file, a zip of numbered parts above that); a battery with a test ID is never in the list or the file. The Registry ID must be an https://, http:// or urn: address. "Paste the Registry IDs" takes the EU dashboard's export (battery ID and Registry ID per line), sets the ones that match, lists the rest with the reason, and never overwrites a recorded ID. It is not passport data: not on the public page, the data, or any other role's pages.

**Product data from the demo** (team, on a test site with the demo on; the live site has no demo family, decision 82): on a demo family "Copy as real product data" (one copy at a time; after the confirm the button reads "Working…"; a copy that fails is undone) makes a real family with its models (with their three answers), batches, documents and sites; a demo site or operator has "Copy as real". The demo stays as it is. A real battery ID on the copy can be created but its first publication is blocked while the passport holds the demo's example values or files (the family, batch, site and operator pages list them; a test ID isn't blocked). "Release new IDs" has a "Test IDs" tick: IDs with TEST in them, for any model (the model is ignored), not counted, usable on demo or real product data, gone when the demo data is reset or cleared. A real battery can't belong to a demo customer; the pickers say "(demo customer: test IDs only)".

**Whole addresses.** The passport ID and the battery ID are shown as their whole address, website included, on the public and detailed pages, the team's and customer admin's battery pages and the versions list (lists keep the short form). Selecting the text and copying it gives the address whole, with no line break. Check at 1280 and 375 px: no sideways scroll, nothing cut.

**API** (`/api/external/v1`, a token in the `Authorization` header):

| Token | Reads | Writes |
|---|---|---|
| A cluster's "Read" token | that cluster's batteries, as its customer user would | nothing |
| A cluster's "Read and write live values" token | the same | the live values (#63, #83, E21, E22, E23 and E24) and uploads of live values, for that cluster's batteries; the extreme-temperature times (E1–E4) are answered "ignored" |
| The team's "Full access" token | every battery | creating batteries (from a released, available serial number), publishing, live values, uploads |
| The demo data's "Demo team (full access)" token | every demo battery; a battery that isn't demo is answered as an unknown ID | creating demo batteries from the demo spares, publishing them; nothing on a battery that isn't demo |
| Any token | — | never a status change (made on the battery's page only; an entry with `"reason": "repair"` is refused, since a repair isn't a status change), and never releasing battery IDs |
| A cluster token of a cluster that isn't authorised | reads | nothing: 403 "The Scania team hasn't recorded your authorisation to update passport data yet." |
| Any token, a removed battery | — | 410 "This battery's passport no longer exists. It was removed after the battery was recycled or exported." (reads and writes) |

The battery, versions and passports answers carry `signatureVerified` and `signatureReason` (`null` when verified). An upload answer has, for each published battery, a `passport` object: `outcome` "new version", "nothing changed", "held back" (with what blocks) or "not published", and `version`.

`/api/passports` (the list of all passports) is for the team only.

## The go-live version: live site, no demo data

For the live site and the owner's PC (no demo). Log in with the team's own account; the tester notes which account and which test IDs were used. Trial batteries are **test IDs on the real product families** (decision 82), never demo batteries.

| # | Scenario | Expected |
|---|---|---|
| G1 | A new, empty database with `FIRST_TEAM_ACCOUNT_EMAIL` and `FIRST_TEAM_ACCOUNT_PASSWORD` set: start the app, log in with them | The temporary password logs in to the "set a new password" step; after choosing 12 or more characters the person opens the team pages. No password is in the app's log. A wrong guess before that is refused. With `TEAM_ACCOUNT_RECOVERY=true` and a new password value, a restart sets it on the existing team account once, and the log warns at every start until the settings are removed. |
| G2 | Start again with the setting still set | One team account; the log says the setting is ignored because a team account exists. |
| G3 | Ten wrong passwords for one account within 15 minutes from one network, then the right one from the same network, then from another network (a phone on mobile data) | The same network is refused with "Invalid email or password. Try again later." (the same words as for a wrong password); the other network logs in with the right password; another account still logs in from the first network; a temporary password set by an admin (works while locked), or the Account page's new password, clears the lock at once; after 15 minutes it ends by itself. |
| G3a | While the lock of G3 is on, a team admin sets a temporary password for the locked account ("Reset password" on its row); type it on the log-in page | It logs in to the "set a new password" step although the lock is on; after choosing a password the account logs in normally from every network. |
| G3b | On the live site, with a test team account: ten wrong passwords from one network (the office), the right one from the same network, then the right one from another network (a phone's own connection). Afterwards a team admin sets a temporary password for the test account | The office is refused with "Invalid email or password. Try again later."; the phone logs in. If the phone is refused too, the proxy isn't passing the client's address (`TRUSTED_PROXY_NETWORKS`, `TRUSTED_PROXY_HOP_LIMIT`): put it right before the site is used. Setting a temporary password clears the count. |
| G4 | Battery families, "Load product data from Excel", **Download the empty workbook**; fill it (or use the owner's Core workbook), choose it with its files, **Check** | The check lists the family, models, batches, sites and operators with their values and units; any problem is named by sheet, row and column; nothing is saved (the product data pages show the same counts). |
| G5 | A workbook with a number typed as "4,7", an "about 220", a "yes" in small letters in a yes-or-no cell, and a model named on the documents sheet that the Models sheet lacks | Four problem lines, each naming sheet, column and model, in words. Load is switched off. |
| G6 | Fix them, **Load**; open the family, a model, a batch, the site and the operator | Everything of the workbook is there; the family shows its state; no value is the demo's example. One `dpp.product-data-loaded` line is in the audit log. |
| G6a | After the load of G6, open each model's page; then check a workbook with a different format for one model | The model page shows the format from the workbook (for example `VPC8C05s-#####`) and a later model did not take the first model's format. The check of the changed workbook shows the old and the new format and how many batteries of the model don't fit; `none` in the cell removes the format. |
| G6b | A workbook with two columns of one heading (a model copied as another name, keeping the old heading), then one with a typed value in a column without a heading | One problem line each: the first names both columns' letters, and on Batches adds that a workbook has one batch per model; the second says "column L has values but no heading in row 1". Nothing is read from those columns. |
| G6c | Check a workbook where a later model's recycled-content share is empty; then write `none` in it | The first check marks the value "taken from Core800"; with `none` the later model has none. An empty later batch column says every value, the year and the site included, is taken from the first model's batch. |
| G6d | With a published battery on the family, check a workbook that changes its model's mass and replaces a document | The block "Published passports change" says how many published batteries are reached and which parts reach them: each gets **one** new version, made after the whole load is saved, with all of the changes. Load gives the battery that one version (version 2, not one per change): its public passport holds the new mass and the document, and its "Saved changes are waiting" line, if it had one, is gone. |
| G6e | A load that stopped part way (a power cut or a closed window; testers can't make one on purpose, so only if one happened): look at the battery before and after | After a stopped load the battery stays on its version, with "Saved changes are waiting". Loading the workbook again publishes it (every load also publishes the waiting changes of the published batteries its workbook reaches, and the check names them: "N more published batteries have changes waiting …"); so does "Publish the waiting changes" on its page. Either way it gets one new version. The hourly check only marks waiting passports; it never publishes. |
| G6f | Right after updating from `new-app-v3.8` or earlier, before any status change: open a published Core battery's page, then load the filled Core workbook (the one with the EU's new rows): **Check**, then **Load** | Before the load the battery says "No status change can be made now: …" and names what is missing, such as "E5 Manufacturing locality", "E7 Manufacturing country", "E8 Batch label", "E10 …", "E11 …" to "E20 …" and "#64 Minimum voltage (the test temperatures)"; live values still save. The check says "N published batteries are built from records this load changes. Each gets one new version …"; if something would still be missing it says "N published batteries of Core800 keep their version until these are filled in: …" and names the values, and the load still saves the changes. After the load the battery has one new version, the public passport still shows its #42 names as they were signed, and "Change status" is offered again. |
| G6g | Make a new model without a serial number format and a new site without a country, and a batch (2027) of that model at that site; save the site's city and country (SWE); then save the model's serial number format `VPC9C05-#####` | The batch has no label after the country is saved. After the format is saved the app says "The 2027 batch of Core900 from Plant North got the label VPC9C05-SWE-2027." and the batch's history says "filled in the batch label" by the person who saved, tagged "The app". Correct the country later: the label stays. Type your own label on the batch's page: it is saved, but refused when another batch of the model already has it ("another batch of this model already has this label"). |
| G6h | On a model with a published battery, empty the test temperatures of a voltage and save; then, in the workbook, give the model a critical raw material that isn't on the EU's list and press **Check**; then save a change to another value on the page | The page refuses the first, naming what would be missing ("… the test temperatures"); fill the part in too, or keep the value as it was. The check shows the second as a problem at the cell. A value that already lacked its part before can still be saved with other changes. A name stored before that isn't on the EU's list shows ticked and marked "not on the EU's list" in the model's critical raw materials; untick it and choose from the list of 34. A name with a comma in it stays one name; in the workbook names are set apart with ";". |
| G6i | Type an internal resistance of 0.045 (45 milliohm) on a model (#78, in ohms); publish; open the passport's page | It shows as stored: 0.045 Ohm, every decimal kept. 0 ohm or less is listed on the battery's EU format card as a gap. |
| G7 | Load the same workbook again; then change one cell and check again | "Nothing to load" with Load switched off; then exactly that one change is shown ("Battery mass 470 → 455") and loading says "1 record changed". |
| G8 | A workbook naming a document file you don't send | The check lists it under "Documents still to come"; the load saves everything else; a later load with the file adds it. |
| G8a | A public document as a file: in the workbook, write `eu-declaration.pdf` in the EU declaration of conformity row (#28) of a model's batch, send the PDF (and keep the other public rows as web links); Check | The check shows "File eu-declaration.pdf (a PDF, …)" for that row and "Web link …" for the link rows. Load; publish a battery of that batch. |
| G8b | Visitor (a private window, not logged in): open that battery's public page and its EU declaration link; then `/dpp/{ID}.json` and the EU view; then ask the link again with the browser's developer tools open (Network) | The link is at the app's address (`/dpp/documents/…`) and opens the PDF with the file's own type, without logging in. The `.json` data and the EU view hold the same address, and the proofs hold. Before the battery is published the same address asks for a log-in. The download carries `Cache-Control: public, max-age=3600` and an ETag; the repeat request answers 304 (a restricted file stays `private, no-store`). A passport that a newer one replaced still downloads its public file for a visitor. |
| G8c | Load the workbook again with a different `eu-declaration.pdf` of the same name; then open the earlier version `/dpp/{ID}/v1` | The check marks the file row "Changed" and the link rows "No change"; the battery gets a new version. The earlier version's link still opens the first file. |
| G8d | On the batch's page, the EU declaration field: "Upload a new file" with a PDF, then a PNG or JPEG for the collection symbol; then try an SVG and a file over 10 MB; then, in a workbook's public row, type `TBD`, then `scania.com`, then `Declaration.PDF` without sending the file, and check each | The page says the file is uploaded and shows the app's address, the file's name, size and who uploaded it, with "Open the file". An SVG or a file over the limit is refused with a reason. In the workbook, `TBD` and `scania.com` are each a problem line naming the cell ("… is neither a web link nor a file's name. Write the whole address, starting with https://, or the name of a PDF, PNG or JPEG file you send with this Excel.") and stop the load; `Declaration.PDF` (any case) without the file is listed under "Documents still to come" and doesn't. |
| G9 | Release `VPC8C05s-00001` for the model with serial number format `VPC8C05s-#####`; then `VPC8C05S-00001`, `VPC7C05-00001` and `VPC8C05-00001` | The first is released and shown with its small letter; the second is refused as the same serial number; the third and fourth are refused naming the format. Nothing is released by a refused call. |
| G10 | Create a battery from a released small-letter serial and publish it; open its address typed in capitals, in small letters and as typed | The same passport every time. The page and the QR code show `…/25S/UN778474481-VPC8C05s-00001`; the data's signature checks ("Verified"). |
| G11 | Release a serial that, ignoring dashes and capitals, is the item of another battery's ID (for example `VBC-1-R1` next to `VBC-1R1`) | Refused, naming the other battery. An ID released earlier that another battery's key already has stays Available but can't be used: the refusal says to void it with a reason on the Battery IDs page. A live battery is still served next to a removed one whose ID differs only in dashes. |
| G12 | Release test IDs ("Test IDs", marked TEST), make a battery of a real model with one, upload its readings, publish; open it as a visitor | It publishes; the page carries the "Test passport" tag and no word "demo"; it isn't counted among the real IDs. "Clear demo data" would remove it: don't press it unless you want that. |
| G13 | As market surveillance or another reader of restricted data (on a test site: `demo.msa@example.test`): open a battery's detail page, then open it again | The use notice shows next to the restricted data. The team's audit log has one "Restricted data opened" line for that reader, battery and day; the second opening adds none. The team and the battery's own customer admin see no notice and leave no line. Open the Registry list as the same reader: the notice shows above the list, and the audit log gets one "registry list" line for that reader and day. Open the accident reports first and the detail page after: each page has its own line. |
| G14 | A customer admin or a team member creates a cluster token | Only "Read" and "Read + write" are offered for a cluster. An older token with more rights is listed with what it can still do, and the team can replace it. A "Read + write" call that changes a published battery gives it a new version by itself. |
| G15 | Open the home page, a public passport, the log-in page and a team page; look at the network and console in the browser | Pages are styled and work; every request goes to the site's own address (Bootstrap comes from `/lib/bootstrap/`); the console shows no policy message; every response carries a content security policy, `X-Content-Type-Options: nosniff`, a referrer policy and `X-Frame-Options`. |
| G16 | Log in, restart the app, reload a page | Still logged in; a form opened before the restart still saves. |
| G16a | On a test site and on the PC (Development) with one database: log in on the PC, copy nothing, then open the test site in the same browser | Logged out on the test site: the two environments' log-ins don't work on each other. In `dataProtectionKeys` every key document has a `cipher` field and no readable key. |
| G16b | On a team page, enter a measured time "now" in the live-values card in a browser whose time zone differs from the server's, then send `measuredAt` without an offset and with one (`+01:00`) to the API | The form says "Read in your time zone (UTC+…)" and saves "now" (not refused as in the future); without an offset the API reads the time as UTC, with an offset as written. |
| G17 | Not logged in, home page: search for the first three or more letters or digits of a published battery's serial number (on a test site `demo-c`; on the live site the start of a real serial) | "No passport is exactly …. Did you mean:" lists at most three serial numbers that start with what you typed, each with its model; each link opens that battery's public page. Capitals, dashes and spaces don't matter (`democ7m` finds DEMO-C7M-0001). Fewer than three letters or digits, or a piece from the middle of a serial (`c7m`), offers nothing: "No published battery passport was found for …". A visitor never gets a "Type more" line, and part of a battery ID or passport ID offers nothing. |
| G17a | Log in as a customer's user, a reader such as market surveillance, or the team, and search the home page for part of a battery ID, a passport ID or a serial number (a piece from the middle, such as `c7m`) | The "Did you mean" list also offers the batteries the Registry lists for that reader and finds by part of any battery ID, passport ID or serial number, at most three; "Type more of the number to see the rest." shows when more match. A battery the reader's Registry doesn't list is found only by the start of its serial number, as for a visitor. The links open the detail page. |
| G17b | Log in as each kind of reader (team, customer admin, customer user, a reader such as market surveillance); also open the log-in address while logged in | The team lands on "To do"; a customer admin on Admin, Batteries (and `/registry` leads there); every other reader lands on the Registry; a logged-in reader who opens the log-in address goes to the same place. A customer's admin sees their customer ID at the top of Admin. |
| G17c | Open an address that doesn't exist (`/no-such-page`), then `/api/no-such-call` | The first shows the "Page not found" page with the home search (status 404); the second is a plain 404 with no page; an error inside an API call answers `{"error": …}` with status 500, and a page error shows "Something went wrong" without details. |
| G17d | Search the home page many times in a minute from one address (only where the rate limit is on and you may; not on the live site) | Past the limit the page says "Too many searches from your address. Try again in a minute."; the API, the `.json` addresses and a passport address asked for data answer `{"error": "Too many requests."}` with 429. A search that finds nothing uses two of the allowance. |
| G18 | A published battery (a test battery on the live site): ask `/dpp/{ID}` for data three ways (`Accept: application/json`, `*/*`, no Accept header), then in a browser, then `/dpp/{ID}.json`, `/dpp/{ID}.eu-proof.json` and `/25S/{ID}` | The first three give the same document in the EU's format, with `contentSpecificationIds` and no `dppHeader`, and a `Link` header naming `/dpp/{ID}.eu-proof.json`; the browser gets the page; `.json` gives `dppHeader` with a `proof`; the proof address gives a proof whose `hash` is the SHA-256 of the EU view without `dppStatus` and `lastUpdate`; `/25S/{ID}` leads in one redirect to `/dpp/{ID}`. A version published before the views were stored has no `Link`, and its `.eu-proof.json` answers 404. |
| G19 | Open a team battery's page (team) and look at the "EU format" card, for a published battery and for a draft | It says whether the passport, as the EU registry reads it, passes the EU's checks; if not, "It lacks:" names each value. For a draft it says what the published passport would lack. "Sent in part" and "Left out" lines are allowed by the EU's checks: "Sent in part" says that only one spare-parts document is sent (#46, or #47 when there is no #46); "Left out" says that after a status change the model's power, internal resistance, round-trip efficiency and expected lifetime in cycles aren't sent, because they are the model's starting values. A battery published earlier keeps the EU view it had. A card that says it passes never lists a lacking value. |
| G20 | (Only on a site with the four `EU_REGISTRY_` settings, with a test token from the EU's test registry or the project owner.) Ask `/dpp/{ID}` for data with `Authorization: Bearer <token>`; then an expired token, a token for another organisation, a token in `?access_token=`, an API token (Basic) and `Bearer x` | The valid token: the four EU views in one object (`detailedComposition`, `complianceTestReportResults` and `batteryStatus` among them), `Cache-Control: private, no-store`; at `.json` it gives the app's own format with the restricted values. Expired: 401 with `WWW-Authenticate: Bearer error="invalid_token"`. Another organisation: 403 with no hint of the right one. A token in the address, an API token and `Bearer x`: 401. Never the public part instead. The team's audit log has one line a day per battery ("opened the restricted data", role "EU registry"), and no token. |
| G21 | In the API reference's workbench, fill in an API token and ask `/dpp/{ID}` | 401: an API token is for `/api` only. Leave the token empty for a passport's address. The Help says so. |
| G22 | Battery IDs, Releases: open a real release, press "Export to Excel"; then "Print labels" on the release's page; then release the serial numbers for "any model" that fit one model's format and print again | The export's last column "QR code" holds a picture in each row; scanning it gives that row's address, and the address cell is a link to it. A test ID's row says "TEST, not for a real battery", a voided ID's "Voided, no QR code". The labels: A4, three to a row, 45 mm square codes with the serial number and model under each, the address in small print, dashed cut lines, and a last page with the addresses; each code scans to the address under it. An ID released for any model names the one model whose format fits it ("Any model" if none or several do). A test release offers no "Print labels". More than 600 labels come in parts. |
| G23 | On a model's page, "Passport values": type `45` in "Search these values"; then `#4`, `E9`, a word from a name (`carbon`) and a word from a value (`Scania`); then `zzzz`; press Esc, then Clear. Do the same on a batch, a site, an operator and a battery's Values page | Only matching values stay: `45` finds #45 and any value holding 45, `#4` finds numbers only, `E9` finds the value labelled E9. A line says "N of M values match."; `zzzz` says "0 of M values match. Clear the search to see them all." Esc or Clear shows everything; Save still saves every value; nothing is lost by searching. The box needs JavaScript. |
| G24 | A family copied with "Copy as real product data": open a model, a batch, the site and the operator | Each value or file copied from the demo has a yellow "Demo value" or "Demo file" mark at its field until it is changed; a real battery ID's first publication is blocked while any is left. |
| G25 | On a draft battery (team): press "Change" beside Batch and beside Economic operator. Then open a published battery | The batch change offers the model's batches only, with "Only while the battery is a draft… for another model, remove the draft and create it again."; the operator change offers the full list; the header shows the new ones and History shows two lines. A published battery has no Change. A new passport's draft keeps its battery's batch. |
| G26 | A new passport from a remanufactured battery: on its draft, "Add an earlier passport…" (it lists batteries of the same customer with the same status that wait for a new passport, and appears only then), then "Remove", then publish a draft with two earlier passports | "Added. Its passport becomes inactive when this one is published."; the draft says "Also made from … Their passports become inactive too."; "Remove" takes one off while it is a draft, and cancelling one of them takes it off too. Publishing makes every earlier passport inactive and links them. Removing a passport (after typing its ID) takes every earlier passport with it. |
| G27 | A customer admin with a second membership (the team adds `demo.north.admin@example.test` as a user of demo-south): Admin, Batteries | The list holds demo-south's batteries too, with the notice "This data is shared with you under the Battery Regulation for your role as Customer admin…" and a Customer filter. The audit log has one "opened the Admin, Batteries list" line for that reader and day. |
| G28 | Team: an address that already has an account, typed in other capitals, in "Add user" | "Add user" says "This address already has an account. Change it from its row in the list." For two accounts that share one address: use the newest password given; don't delete either account or change either address on the Users page; tell the people who run the app. |
| G29 | Team: open `/admin/leftover-files` (there is no menu link) | A list of files the database stores that nothing in the app points to, and of document records whose battery, model or batch is gone. It only lists: nothing is deleted. Each file shows its date. |
| G30 | The economic operator's page (#7) and the manufacturing site's page (#12): the identifier; then the batch editor's #49 to #52 | The fixed start `iso6523-actorid-upis::0060:` is shown, and the hint says to type the 9-digit DUNS number (the start is added); any other form is kept whole. #49 to #52 show "Not needed from Feb 2027" and never block publishing. |
| G31 | A published battery's page (team), then the detail page as any reader that sees "Negative events" | The menu has no "Passport values" entry (the values are in the overview). The detail page's #92 reads "N accident reports" and opens the accident page. The header says "Model: <model name>". |
| G32 | A published battery, Change status: read the window; open "Change the values" | The choices are "Prepared for re-use…", "Remanufactured", "Repurposed" and "Waste", and for the team "Correct the values"; there is no "Repaired". The values (step 2) are folded under "Change the values"; the fold opens by itself for "Correct the values" and when a value is missing or refused. |
| G33 | A family's page (team): the side menu | Family (name and picture, "Copy as real product data" for a demo family, Remove), Models (choose or add one), then for the model shown: Passport values ("N of M filled"), Three questions, Picture and modules, Batches. "Other models" switches model; on a phone a Section list does. |
| G34 | A model's Batches tab: "Add batch" with "Start from" Empty, then a copy of an earlier batch, then a year and site that already exist | A copy brings the values and documents, and the page says to check them; a batch that can't be made adds nothing, and says why. |
| G35 | The Models workbook's check with a wrong cell in "Battery mass"; then the same value on the model's page | The check names the workbook's own row ("Models, Battery mass, …"); the model's page calls the value "Battery weight". The external API's `name` for #21 is still "Battery mass" (and "Information on accidents" for #92): an integration's contract. |
| G36 | A model's histograms: open a battery with the two histograms (a battery system export that has them) on its Live values tab | The temperature histogram has 24 bands (below −40 °C, then 5 °C steps, the last from 70 °C), the state-of-charge histogram 20 bands of 5 %; empty bands are left out until "Show all N bands". |

## Acceptance checklist

- [ ] On a test site: "Reset demo data" finishes and shows the tokens once. On the live site and the owner's PC the card says the demo is switched off and has no Reset button.
- [ ] Go-live version, live site: scenarios G1 to G17d hold, with test IDs on the real families.
- [ ] A public document kept in the app (G8a to G8d): the load check shows "File …" and "Web link …"; a visitor who is not logged in downloads it at the app's document address once a published passport uses it (before that the address asks for a log-in); the passport's data and the EU view hold the address and their proofs hold; a new file gives a new version and the earlier version still opens the first one; a file over 10 MB, an SVG or any other type is refused. The document address counts towards the public read limit.
- [ ] Every row of the scenario matrix holds, for every reader.
- [ ] The two badges show on every passport page with the right status. The Battery badge never shows to the public.
- [ ] Battery IDs: a range releases and opens the release's page with every ID Available; its "Export to Excel" opens with that release's IDs, one row per ID, its QR address as a link and its QR code as a picture; "Print labels" opens a sheet of A4 labels with 45 mm codes.
- [ ] The Battery IDs page opens on Releases, with the real IDs' counts at the top; All IDs shows test IDs only with "Show test IDs" ticked, and voided IDs only with "Show voided" ticked (or the status Voided chosen); Releases shows a release whose IDs are all voided only with it ticked, and its own page lists every ID; Void… is in a row's ⋯ menu.
- [ ] A release with a wrong count, a repeated or already released serial number, or one with a space or a double dash lists every reason and releases nothing.
- [ ] A serial number with a small letter (VPC8C05s-00001) is released and shown as typed, in its battery ID and passport ID too; the same serial number in other letters (VPC8C05S-00001) is refused as the same serial number; its pages, data address, `/verify` and the API answer with the ID typed in capitals, in small letters or mixed, and always give the ID in its one form.
- [ ] A model with a "Serial number format" (VPC8C05s-#####) refuses a serial number that doesn't fit, naming the format: at release for that model, when creating a battery of it, at "Change its battery ID…" and when a draft's serial number is corrected. A model without one takes any serial number; test IDs aren't checked.
- [ ] Create battery picks a released serial number (no typing); the draft shows its battery ID and QR code at once; the ID turns Used.
- [ ] "Change its battery ID…" on a draft takes another available ID and gives the old one back; a voided ID is never offered again.
- [ ] Scanning a released, unpublished ID shows "Not published yet"; a voided one "Not available".
- [ ] With one of the three ID settings missing, the Battery IDs page shows a red notice naming it; nothing can be released, creating a battery from a released real ID is refused, and the demo data still works.
- [ ] DEMO-C13M-0002 says "Not ready to publish yet" and lists #17; filling it in and pressing Publish gives a signed version 1 with a QR code, and its ID turns Published. DEMO-C7M-0002 says "Ready to publish".
- [ ] No status window (customer admin or team) offers "Repaired", and no role's detail page shows a repair history. An upload entry with `"reason": "repair"` is refused at the check. After a repair that changed a value, the team uses "Correct the values": the status stays and a new version is made. The cluster admin's window has no "Correct the values".
- [ ] Hand-over: demo-fleet's DEMO-CORE-0001 waits on the "Waiting for you" card on demo-north's Admin, Batteries; Accept moves it, and demo-fleet then sees it as the public does.
- [ ] Market surveillance marks a passport invalid from the "Condition and use" tab's button, after a confirm step; the public page says so; only the team undoes it.
- [ ] A customer admin's Waste asks a second question; only the team undoes it ("Undo the waste", with a reason), and the battery goes back to the status of the version before.
- [ ] The team withdraws an accident report with a reason: its file is gone, the audit log has who, when, why and the file's name, and the cluster's history shows one line.
- [ ] "Add user" with an address that already has an account adds the membership only, and its name and password stay as they were. The account page asks for the current password to change the password or the e-mail.
- [ ] A real battery ID can't be created on demo product data, and the refusal says which of the batch, model and operator is demo and the way out; a demo account sees the visitor's page on a battery that isn't demo.
- [ ] A new model says "Not answered yet" for each question, its batteries can't be published, and nothing says "Complete" for it; answering Yes to cycling use lists #82 and the other cycling values as needed, No removes them from the list.
- [ ] A published battery of an unanswered model: the Status section says "No status change can be made now" with who adds what; live values, notes and marks still work.
- [ ] A missing value holds a saved change back: "Saved changes are waiting" on the battery and the list; adding the value publishes it by itself and the message says so; "Check all passports now" gives its line and publishes nothing.
- [ ] #57 is listed as needed; the warranty takes 8 years or 18 months and refuses 0, "P99999999999Y" and a unit of X without an error page; "Correct the values" adds a missing warranty once.
- [ ] A new battery created with the battery system's export for its serial number has its state of charge and cycles, says the temperature is missing, and (for an export from another serial) creates nothing; without a production date that can be true (2000-01, or the all-zeros date of the real exports) its manufacturing date is the month of the export and the message names that month; a date typed on the form is kept.
- [ ] Every "Verified" is Verified under the site's key; with another key it says "Not verified: signed with a key this site doesn't know", with the earlier key listed it is Verified again; `/.well-known/did.json` lists the keys; a passport with its proof damaged says "Not verified" and the page still opens.
- [ ] `/dpp/{ID}.json` gives the public part in the app's own format and a proof that checks from outside; `/dpp/{ID}` asked for data gives the EU's format (`contentSpecificationIds`) with its proof at `.eu-proof.json`; neither holds a value only some readers may see; the page and the data agree.
- [ ] The notified body's detail page has a "Dismantling and safety" tab (materials, dismantling manuals, part numbers, spare parts, safety measures) and a "Test reports" tab, and no "Condition and use" tab; the public data is the same as before.
- [ ] A cluster that isn't authorised: its admin reads and can change nothing, with the line; its token gets 403; after the team's tick everything works; a hand-over is accepted only when both clusters are authorised.
- [ ] Invitations: "Add user" has no password field; the page shows the one-time password once, with a copy button and "Give this one-time password to … It works until … (UTC)"; reloading the page doesn't show it again; the row says "Invited, not logged in yet (until …)"; the one-time password leads to "Change temporary password" and the own password then works; a customer admin adding an existing address only joins it to the customer.
- [ ] An invitation older than 7 days is refused and the row says "Invitation expired"; "Make a new one-time password" makes a new one, shown once, and the old one-time password stops working.
- [ ] "Forgot password?" on the log-in page opens the mail program with the request to the password helper (the typed address in the text). "Reset password" twice: each answer shows in the row without the page reloading; only the second works; the person's old password stopped working at the first; at the log-in they must choose their own. A customer admin can do it only for their own customer's people; nobody can do it for their own account.
- [ ] Software versions (hidden, `DPP_SOFTWARE_VERSIONS` unset): after the update no team page shows a software version; each real model's page shows its Performance and durability section with the values it had; public passports are unchanged; the audit log has one line "One-off step for software versions: …"; "Check all passports now" finds nothing to put right.
- [ ] Editing a Performance value (#57) on the model's page asks first, names how many batteries it reaches, and gives each published one a new passport version.
- [ ] Open a model's page: no "Software versions" list and no "Add version"; Create battery has no software version picker; a battery page shows no software version; the Help names none. (With the setting on, the picker offers the model's versions, with the only one already chosen, and an export whose software number differs from the battery's version gives the note "The export shows software …; this battery is on …" and changes nothing.)
- [ ] Guest access: as a customer admin, give a new address guest access to one battery with the last day in a week; the flow receives `kind: guest-invite`; at the first log-in the guest's Registry shows only that battery, and another of your batteries shows public data only.
- [ ] End the guest's access early: the guest's Registry is empty. Guest access for an address that already has an account shows no password and keeps its name and password. Handing the named battery over to another customer takes it out of the guest's list.
- [ ] As the guest, `/cluster-admin/users`, `/admin/clusters` and the API are all refused. A customer admin can't change the name or password of a person another customer has given guest access.
- [ ] Create battery: #13 is filled in with "Scania Industrial Batteries"; on a battery whose #13 says "None" the page shows the provider reminder.
- [ ] The team records a battery's EU registration (one by hand, several by pasting); the list's count and the EU upload file follow; a test-ID battery is never in them; nothing of it shows to anyone else.
- [ ] The team removes the passport of a recycled battery after typing its ID: every address answers 410 with the sentence, its earlier passports go too, the ID can't be used again, and "Check all passports now" has nothing to put right.
- [ ] "Copy as real product data" gives a real family; a real ID on it is accepted and its first publication is blocked until the examples are replaced; a test ID publishes at once, isn't counted and goes with the reset.
- [ ] The passport and battery IDs show as whole addresses, and selecting one copies it whole.
- [ ] A file that can't be saved says why and what to do in the card's first message (for example an entry with a status, "status changes are made on the battery's page", or with `"reason": "repair"`, "a repair isn't a status change; leave reason out, and if a value changed, the team corrects it with \"Correct the values\" on the battery's page").
- [ ] Uploading the help's sample files on DEMO-C7M-0001 shows the check before saving, then saves. A reading measured earlier than the one the battery already has says "Older than the saved reading (…): kept in the history only", and the check never shows the extreme-temperature times (E1–E4).
- [ ] The API answers each token as in the API table, and refuses what it should with a plain message.
- [ ] The public and detail pages print on A4 with every tab open (browser print).
- [ ] The editors' "Search these values" (G23), the demo-value marks (G24), a draft's Change for batch and operator (G25) and the earlier passports of a new passport (G26) work as the rows say.
- [ ] A customer admin's Admin, Batteries lists the batteries of a customer they are only a user of, with the use notice, and the audit log has one line a day (G27).
- [ ] One account per address, an invitation keeps its end date, and `/admin/leftover-files` only lists (G28, G29).
- [ ] The fixed start of #7 and #12, the "Not needed from Feb 2027" marker of #49 to #52, and the first Tab stop "Skip to content" on every page (G30; "The top bar").
- [ ] The EU format card says "Sent in part" for one spare-parts document, and "Left out" after a status change (G19).
- [ ] The names the Commission set are on every page and in the Help; the external API keeps the old ones (G35).
- [ ] Every page works at a phone's width (375 px) and at 150 % Windows scaling, with every element fully visible.

## Known limitations

- **Fallback admin:** it has no password in the app. Outside Production it works only when the person who runs the site has set `DEMO_ADMIN_PASSWORD`; in Production the app doesn't start with it switched on. Test with the team's own account.
- **Real IDs need the settings:** without `DPP_ID_AGENCY`, `DPP_ID_COMPANY` and `DPP_ID_BASE_URL`, the Battery IDs page shows a red notice naming the missing ones, and nothing is released or created from a released ID. The demo data still works, with test IDs (`urn:x-battery-pass:TEST-…`), as on a developer's PC.
- **Pack temperature:** the battery system's export has no pack temperature yet; each export's notes say so, and it is typed on the battery. The export team has also been asked for the modules' serial numbers and the cycle definition.
- **After an update:** every model is "not answered" until the team answers its three questions, and no cluster is authorised until the team ticks it. Neither is a fault. The first passport check runs a minute after the app starts.
- **Sign-in keys:** the first start of this version makes new sign-in keys, so everyone is logged out once; changing the signing key does it again. The keys are kept in the database encrypted with a secret made from the signing key, and each environment (the live site, a developer's PC) has its own, even on one database: a cookie from the PC is refused on the live site.
- **A model's serial number format comes with the Excel load** (the check shows old and new format and how many batteries don't fit; `none` removes it; a later model never takes the first model's). It can also be set on the model's page.
- **No way back:** a database written by this version (a model answered, a passport published, a copy made) can't be opened by the earlier version.
- **Removing a passport can't be undone.** Test it on a demo battery on a test site only; the reset brings that one back. On the live site never remove a real battery's passport to try it; use a test battery.
- **Hand-overs:** no e-mail (decision 144): the sender's page says the receiving customer's admins see it in their battery list when they log in, and they find it on Admin, Batteries. A waiting hand-over is cancelled when the passport stops being active (inactive, invalid, marked for deletion), with a line in the audit log; a status change to waste alone leaves it waiting.
- **Signatures:** each version is signed when published; live values and accident reports change it in place without a new signature, by design.

## Bug report template

```text
Title:
Account (role) used:
Battery (serial number) and page address:
Screen width and browser:
Steps:
1.
2.
3.
Expected:
What happened:
Screenshot or file:
```

## Improvement suggestion template

```text
Page:
Who would use it (role):
What is hard today:
Suggestion:
```
