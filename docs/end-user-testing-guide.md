# End-User Testing Guide

A step-by-step script for each kind of reader, on the demo data. Start with `docs/qa-test-pack.md` (accounts, the matrix of who sees what, the checklist). `docs/sample-cluster-test-accounts.md` lists the accounts and batteries.

Before each round:
- On a test site with the demo on: a team member presses **Reset demo data** (Clusters tab, at the end) and copies the tokens shown once. On the live site and the owner's PC there is no demo (decision 82): skip this, and do part 8 with the team's own account.
- Use one browser. Log out before logging in as the next account (your name at the right of the top bar opens the account menu with "Log out").
- On every page and in every window, check each element is fully visible: scroll it into view, and nothing covers it.
- Check at a desktop width, at a phone's width (375 px) and at 150 % Windows scaling.

Each step says what to do, then **Expected:** what should happen.

## 1. Anyone, not logged in

1. Open the home page and search `DEMO-C7M-0001`.
   **Expected:** the public page opens:
   - the Passport badge, but no Battery badge;
   - the key figures and the public sections as tabs;
   - the QR code, and the family's or model's picture.
2. Scan or open the QR code's address.
   **Expected:** the same public page.
3. Open `/dpp/DEMO-C7M-0001/detail`.
   **Expected:** the log-in page.
4. Search `DEMO-C7M-0002` (a draft).
   **Expected:** not found. Drafts are the team's only.
5. Search `DEMO-C7M-0003`.
   **Expected:** the passport says it is invalid, with the date, and no reason.
6. Search `DEMO-C13M-0001`.
   **Expected:** the newest passport, with a line that it replaces an earlier passport of this battery. No battery status is named.
7. Print the public page (Ctrl+P, A4).
   **Expected:** the QR code, the page's address and "Printed …" at the top, every tab open, and no menus or buttons.
8. Open `/dpp/UN778474481-TEST-DEMO-C7M-0001.json`, with no log-in.
   **Expected:** the public part as data in the app's own format, with a `proof`, and no #13 (service provider) and no battery status. Select the Passport ID and Battery ID on the page and copy: each is the whole address, with no line break.
   Then open the same address without `.json` in the browser, and ask for data with a tool (`Accept: application/json`).
   **Expected:** the browser gets the page; the tool gets the passport in the EU's format (a document with `contentSpecificationIds`, no `dppHeader`) and a `Link` header to `/dpp/UN778474481-TEST-DEMO-C7M-0001.eu-proof.json`, which gives its signature.
9. Open `/.well-known/did.json`.
   **Expected:** the site's public keys, no private part. The proof's key ID in the data is one of them.
10. Open a passport address the team removed (section 4, step 25), also its `.json` and `/v1`.
   **Expected:** every one answers 410: "This battery's passport no longer exists. It was removed after the battery was recycled or exported."
11. On the home page, search `demo-c`.
   **Expected:**
   - "No passport is exactly demo-c. Did you mean:" and at most three serial numbers that start with what you typed, each with its model (DEMO-C13M-0001, DEMO-C7M-0001, DEMO-CORE-0001), each opening that battery's public page;
   - capitals, dashes and spaces don't matter: `democ7m` offers DEMO-C7M-0001.
12. Search `c7m` (the middle of a serial number), `dd` (two characters) and `dpp` (part of an ID).
   **Expected:** no list: "No published battery passport was found for …". A visitor's near matches start at the beginning of a serial number and need three letters or digits.
13. Open `/no-such-page`, then `/api/no-such-call`.
   **Expected:** the first shows the "Page not found" page with the home search (status 404); the second is a plain 404 with no page.
14. On the home page, `/help` and `/login`, press Tab once and then Enter.
   **Expected:** the first Tab stop is "Skip to content" (it shows when it has focus), and Enter moves to the page's main part.

## 2. Customer user: `demo.north.user@example.test`

Log in.
**Expected:** you land on the Registry. The top bar has Registry and Help; your name opens the account menu (your e-mail, the role "Customer user", "Customer: Demo North Operations", "Your account", the light or dark mode, "Log out").

1. Open the Registry.
   **Expected:** DEMO-C7M-0001 and DEMO-C7M-0003 only (demo-north's published batteries), each with both badges.
2. Open DEMO-C7M-0001's detail page (its icon in the Registry).
   **Expected:**
   - tabs "Condition and use", "Dismantling and safety" and "Live values", then the public sections; no "Test reports" tab (that one is for the authorities) and no Modules tab (modules show nowhere, decision 146);
   - every changing value shows a short date; the ⓘ beside it (on hover, or on the tab) says when it was measured or entered and how, and gives the value's number in the EU's long list (for example #79);
   - "Condition and use" holds the purchaser's values, with no repair history.
3. The Live values tab.
   **Expected:** the latest state of charge and cycles, each with its last 7 days; short bar charts for the time at each temperature and at each state of charge (bands with no time are left out; "Show all N bands" shows them); the latest readings as a list, with "Show all N readings".
4. Open `/dpp/DEMO-C13M-0001/detail` (demo-south's).
   **Expected:** the public sections only.
5. Open `/help`.
   **Expected:** "Find a passport", "What each reader sees", "Statuses", "Print a passport", "Your account", "Your batteries" and "Need more access?". No customer admin or team parts. "Find a passport" says what the search offers and where each reader lands after logging in.
6. Open your name in the top bar, then "Your account".
   **Expected:**
   - the fields "Your name" and "Your e-mail", and "Your role: Customer user" as text;
   - the account menu names the customer;
   - changing the name alone saves; changing the password or the e-mail asks for "Current password", and a new password of fewer than 12 characters is refused.
7. Open a battery that isn't demo (the team makes one with a real released ID and real product data) at its public address, then its detail page.
   **Expected:** the visitor's page only, with no extra sections.

## 3. Customer admin: `demo.north.admin@example.test`

1. Log in.
   **Expected:** you land on Admin, Batteries: demo-north's batteries, "Your customer ID: demo-north" at the top (with a button that copies it), and a "Waiting for you" card for DEMO-CORE-0001 from demo-fleet. The top bar has Admin (with the number of hand-overs waiting) and Help, and no Registry; `/registry` leads to the same page. Users and API tokens are beside Batteries.
2. Open DEMO-C7M-0001's battery page (its battery-page icon).
   **Expected:**
   - a header with the picture, the two badges and the facts;
   - a side menu with one section at a time;
   - on a phone, a section picker, and the actions in a bar at the bottom.
3. Live values: change the state of charge and save. The form offers the state of charge and the charging and discharging cycles.
   **Expected:** saved in place, with no new version; the detail page shows the new value with its time. A reading measured earlier than the one already saved goes into the history only.
4. Accident reports: "Add a report" with a small PDF.
   **Expected:** listed. The passport's accident page lists it for the battery's readers.
5. Change status: open the window and read the choices, then Cancel.
   **Expected:**
   - "Prepared for re-use and placed on the market again", "Remanufactured", "Repurposed" and "Waste"; no "Repaired" (a repair isn't a status change) and no "Correct the values" (only the team makes that change, section 4, step 31);
   - every choice and button in the window is fully visible at every size.
   Then choose "Waste" on a battery you can spare, such as one the team has made for the test.
   **Expected:** a second question ("Yes, it is waste" or "No, go back"). After "Yes", the status is waste and only the team can undo it (section 4, step 8).
6. Open the battery page's History.
   **Expected:** every change has a line with who and when; there is no "Add a note" and no repair entry.
7. Upload a file: download "An upload file" from `/help`, choose it, then "Check the file".
   **Expected:** the check lists what would change: the state of charge (#63) with its value now and in the file, and "Will be saved" beside it. "Save" saves it, and it shows under Earlier uploads. Change the file's `measuredAt` to a day before today and check again: the line says "Older than the saved reading (…): kept in the history only".
8. Hand over…: type the receiving customer's ID, `demo-south`.
   **Expected:**
   - the app shows "Demo South Operations" to confirm, and says their admins find it at the top of their Admin page;
   - after confirming, the battery waits and stays demo-north's until demo-south's admin accepts;
   - no e-mail goes out (decision 144): the page says the receiving customer's admins see it in their battery list when they log in;
   - a waiting hand-over is cancelled by itself when the battery's passport stops being active (for example when a new passport replaces it).
   - (Cancel it, or have `demo.south.admin` decline, to keep the demo as it was.)
9. On Admin, Batteries, on the "Waiting for you" card, press Accept for DEMO-CORE-0001.
   **Expected:** it becomes demo-north's. `demo.fleet.user` then sees it as the public does.
10. Admin, Users and API tokens.
    **Expected:**
    - "Give guest access" with a new address, one battery and a last day next week: the "Guests" list shows "Invited, not logged in yet"; logged in as the guest, the Registry shows only that battery and nothing else of demo-north; "End access" on the row makes it "Ended on …" and the guest's Registry empty;
    - "Add user" with a new address (no password field) makes an account in demo-north and shows its one-time password once, with a copy button ("Give this one-time password to … It works until … (UTC) …"); reloading the page doesn't show it again; the row says "Invited, not logged in yet (until …)"; the one-time password leads to "Change temporary password", and the person's own password then works;
    - "Reset password" on a user's row (confirm first): the temporary password shows in the row, once, without the page reloading; the person's old password stops working; logging in with it leads to "Change temporary password"; "Forgot password?" on the log-in page opens your mail program with a ready request to the password helper;
    - "Add user" with an address that already has an account, even in other capitals, is refused: "This address already has an account. Change it from its row in the list.";
    - "Add user" with `demo.msa@example.test` and a typed password gives "This person already has an account. They were added to your customer; …", and the name and password stay as they were;
    - a person from another customer, a team account or your own account can't be changed: "You can't change this person's account here. Ask the Scania team.";
    - the x beside a customer asks first ("Remove from this customer"), then removes the person;
    - a typed password of fewer than 12 characters is refused;
    - a new token's value is shown once;
    - "Deactivate token" switches a token off.
11. Open a demo-south battery's page address, e.g. a manage link copied from `demo.south.admin`'s Admin, Batteries.
    **Expected:** refused.
12. After the team has taken demo-north's written authorisation away (section 4, step 23), open DEMO-C7M-0001's battery page again.
    **Expected:** a line says the Scania team hasn't recorded your authorisation; every section shows its values and no form; Change status and Hand over are disabled and open no window; declining or cancelling a hand-over still works and accepting doesn't.
13. With a model's questions unanswered (section 4, step 21), open a published battery of that model, Status section.
    **Expected:** "No status change can be made now: the passport can't get a new version until …", naming what is missing and who adds it; no "Change status". After the missing live value is typed: "Version N of the passport is published, with the saved changes that were waiting."
14. The team adds `demo.north.admin@example.test` as a user of demo-south (Admin, Users). Log in again as `demo.north.admin`, open Admin, Batteries.
    **Expected:** demo-south's batteries are listed too, with the notice "This data is shared with you under the Battery Regulation for your role as Customer admin…", and a Customer filter. (Take the person off demo-south again afterwards.)

## 4. The team

Log in.
**Expected:** you land on "To do": boxes for drafts with missing values, saved changes not yet public, hand-overs waiting, battery IDs running low, uploads with refused values and batteries not yet in the EU registry. A box with nothing to do says so; each line opens the page where it is done. The top bar has To do, Admin, Registry and Help.

1. Admin, Batteries tab.
   **Expected:** every battery, drafts included, one row per battery, with both badges.
2. DEMO-C13M-0002 (a draft with one value missing).
   **Expected:**
   - "Not ready to publish yet": the missing value (#17, Manufacturing date) is listed once;
   - each field says required by Feb 2027, required later or conditional;
   - Publish stays blocked until the Feb 2027 values are in.
3. Fill it in, and Publish. Then open DEMO-C7M-0002 (a draft that is ready) and Publish it.
   **Expected:**
   - DEMO-C7M-0002 says "Ready to publish", with no missing value;
   - version 1 is published, signed, with a QR code;
   - the public page opens from the QR code;
   - the detail page says "Signature: Verified".
4. Change a model value used by published batteries.
   **Expected:** the editor lists the affected passports and asks before publishing new versions.
5. DEMO-C7M-0001, More: Mark as invalid or for deletion…, Invalid, with a reason, then Continue and "Yes, mark it".
   **Expected:** the header's red line shows the reason and one Undo. The public page says invalid. Undo it.
6. DEMO-C13M-0001.
   **Expected:**
   - the chain of three passports, the older two inactive and read only;
   - "Change status" isn't offered on an inactive passport.
7. A published battery: Change status, Remanufactured.
   **Expected:**
   - the battery page asks who places it on the market;
   - "Scania" makes a draft new passport from the old battery;
   - the draft's Economic operator has a "Change" (the full list); a draft made from a battery keeps that battery's batch;
   - publishing it makes the old one inactive and links the two.
8. The battery the customer admin set to waste (section 3, step 5): open its battery page, Change status, "Undo the waste", with a reason.
   **Expected:** the battery goes back to the status of the last version before the waste, a new version is published, and the history shows the undo.
9. DEMO-C7M-0001, Accident reports: "Withdraw…" beside the report the customer admin added, with a reason, then confirm.
   **Expected:**
   - the report disappears from the accident page and its file can no longer be opened;
   - the audit log has who, when, why and the file's name;
   - `demo.north.admin`'s History shows one line: "The manufacturer's team withdrew an accident report".
10. Cluster: Change on a battery.
   **Expected:** it moves at once, and the move is in the audit log.
11. Battery IDs tab: release VPC-12221 to VPC-12230 with "Release new IDs": quantity 10, reference "PO 4512, line 2", model Compact 7M.
   **Expected:** the release's page opens with "Released 10 battery IDs. Export them to Excel for the labels.", and its ten IDs Available, each with its battery ID (`UN778474481-VPC-12221` …).
12. The same, with VPC-12228 to VPC-12240 and quantity 12, and VPC-12401 twice and "VPC 12402" (with a space) in the list.
   **Expected:** nothing is released; the Release new IDs tab lists the reasons ("that is 13 IDs, not 12", "already released", "in this release twice", "only letters A–Z or a–z, digits 0–9 and single dashes") and keeps what you typed. A serial number with a small letter is allowed: VPC8C05s-00001 is released and shown as typed, its battery ID reads `UN778474481-VPC8C05s-00001`, VPC8C05S-00001 is then refused as the same serial number, and its pages open with the ID typed in capitals, in small letters or mixed. With "Serial number format" VPC8C05s-##### on a model's page, a release for that model, a new battery of it, "Change its battery ID…" and a corrected serial number on a draft refuse a serial number that doesn't fit, naming the format.
13. The Releases tab, then Open on PO 4512, line 2, then Export to Excel, and then Print labels.
   **Expected:**
   - Releases lists PO 4512, line 2 and the demo data's release, tagged Test; the counts at the top are the real IDs only;
   - an Excel file with that release's ten IDs, one row per ID: serial number, battery ID, QR code address (a link), model, reference, released by and when, status, and the QR code as a picture; scanning a picture gives its row's address;
   - a sheet of labels (press "Print or save as PDF" and print at 100 %): A4, three to a row, each QR code 45 mm square with the serial number and model under it, the address in small print and dashed cut lines, and the addresses listed on the last page. Each code scans to the address under it. The demo data's release offers no "Print labels".
14. Create battery: a Compact 7M batch, pick VPC-12221.
   **Expected:** the picker offers Compact 7M's IDs first, then any model's, then the test IDs (the demo's spares); the draft shows `UN778474481-VPC-12221` and its QR code; the ID is Used. No software version is asked for or shown (the setting `DPP_SOFTWARE_VERSIONS` is off); with it on, the model's only version is already chosen and the page shows it.
15. On that draft, More: Change its battery ID…, VPC-12222.
   **Expected:** the draft now has VPC-12222 and its ID; VPC-12221 is Available again.
16. All IDs: search VPC-12230; in its row's ⋯ menu, Void…, with a reason. Then tick "Show voided", and then "Show test IDs".
   **Expected:** it leaves the list until "Show voided" is ticked, then shows as Voided with the reason; the create picker no longer offers it; the test IDs show only once ticked.
17. Logged out, open `/25S/UN778474481-VPC-12223`, then `/25S/UN778474481-VPC-12230`.
   **Expected:** "Not published yet", then "Not available".
18. Clusters tab: Demo data, Clear demo data.
   **Expected:**
   - the demo records go, the "Demo" release with them, and real data stays (PO 4512's IDs included);
   - Reset demo data brings them back.
19. Create battery with a real released serial number, on a demo batch, model or operator.
   **Expected:** refused with a plain sentence: a real battery ID can't be used with demo product data. The same battery on real product data is made. "Change its battery ID…" on a demo draft offers test IDs only.
19a. Users tab, "Guests" (the button jumps to it): every customer's guests are listed with their customer. "Give guest access", choose demo-north and one of its batteries: the one-time password shows in the window, once, with a copy button; "Done" brings the list back with the guest. Ticking another customer's battery is refused in the window. "Save" and "End access now" on a guest's row come back to this tab. The audit log names you, never the password.
20. Users tab: "Add user" with an address that already has an account.
   **Expected:** "This address already has an account. Change it from its row in the list." Giving an account that has no role across the app one, without a new password, is refused; with a new password it is saved. Your own account and the last team account can't be lowered.
21. Families, a model, "Three questions about model …" (a new copy of Compact 7M is unanswered).
   **Expected:**
   - each question says "Not answered yet", with the line that its batteries can't be published until all three are answered; the model and its batch say "Questions to answer", never "Complete";
   - a battery of it says "Not ready to publish yet", with "Answer the model's three questions" first;
   - Yes to cycling use lists #82 and the other cycling values as needed, No says "Not needed: this model isn't made for cycling use.";
   - on a model with a published battery, a Yes the battery lacks the values for asks first, with "Save the answers anyway";
   - a warranty of 8 years is kept as P8Y and shows "8 years" (18 months shows as 18 months); 0 and "P99999999999Y" are refused with "The warranty must be a whole number of years (1 to 100) or months (1 to 1200)."; the rated capacity #57 is listed as needed.
22. New battery, with the battery system's export for its serial number (the help's export file, for a draft's serial).
   **Expected:** "Draft battery created with its export's readings. Saved: N values (the number depends on the file)." The overview shows the state of charge and cycles; #87 is not asked for: the passport shows the battery system's temperature histogram there, and it never holds up publishing. The export's extreme-temperature times (E1 to E4) are not kept. If the export has the two histograms, the Live values tab shows them as bars (time at each temperature, time at each state of charge). An export for another serial creates nothing. The manufacturing date is the export's production date; when the export has none that can be true (before 2015-01, after the export, or the all-zeros date of the real exports), it is the month of the export, and the message says "The manufacturing date was taken from the export's date, YYYY-MM, …". A date typed on the form is kept.
23. Clusters tab, open demo-north: "Written authorisation": take it away, then record it again with today's date.
   **Expected:** the row's tag changes between "Authorised …" and "Not authorised"; the audit log has both entries; a future date is refused; with it away, `demo.north.admin`'s page and token are read only (section 3, step 12); "Reset demo data" keeps it away if you took it away, and ticks the others.
24. A published battery whose model says Yes to a question it lacks a value for (step 21), then the battery list.
   **Expected:** "Saved changes are waiting on N published batteries: …", with links, also while a search is typed. Press "Check all passports now": "Checked N published batteries: …" and nothing is published. Add the missing value as the customer admin or team: the passport gets its new version, and the waiting line is gone. "Publish the waiting changes" appears only when a change waits and nothing is in the way.
25. DEMO-CORE-0003 (waste, marked for deletion): "Remove the passport…".
   **Expected:** a window that says it can't be undone and asks for the battery's ID; a wrong ID gives "Not removed: type the battery's ID exactly as it is shown, to confirm."; the right one removes it ("The passport of battery … is removed."). It is gone from the list; its addresses answer 410 (section 1, step 10); creating it again is refused; the audit log has one entry. Reset demo data brings it back.
26. A published real battery (not demo): its "EU registry" section.
   **Expected:** "Not recorded yet"; the list says "N published batteries are not yet in the EU registry" and offers the EU's upload file (JSON). Record a day and "EUREG-TEST-42": refused, the Registry ID must be an https://, http:// or urn: address; record "urn:eu:dpp:test-42": "Registered on …", and the line is gone. A battery with a test ID is never in the list or the file. "Paste the Registry IDs": paste a line with the battery's ID and a urn: address, and the page lists it as set; paste it again and it is listed as already there. A day in the future is refused. The public page, the data and the detail page as the customer admin don't show it. A demo battery has no such section.
27. Families, Compact (demo): "Copy as real product data", then Release new IDs with "Test IDs" ticked, then Create battery.
   **Expected:**
   - the copy is a real family with its models (answers copied), batches, documents and sites; the demo family is as it was; a second press while one copy runs says "A copy is already running";
   - a real battery ID on the demo batch is refused with a sentence naming what is demo and the way out; on the copy it is made, but its first publication is blocked with lines such as "Still the demo's example value: #25 …" until they are replaced; a test ID on the copy or on the demo batch publishes at once;
   - Battery IDs: the test release isn't counted and goes with the reset; a real battery can't go into a demo customer ("A real battery can't belong to a demo customer.").
28. A key change (only with the person who runs the site): restart the app with another `BATTERY_PASS_SIGNING_PRIVATE_KEY_BASE64`.
   **Expected:** the battery page's versions say "Not verified / Signed with a key this site doesn't know." (the team's page also says to list the earlier key in `BATTERY_PASS_SIGNING_TRUSTED_PUBLIC_KEYS`), the public data says `"proof": null`, and with the earlier key listed everything is Verified again.
29. A model's page, "Passport values", the box "Search these values".
   **Expected:** type `45`, a part of a name (`carbon`) or part of a value: the values that don't match step aside, and a line says "N of M values match."; a search with no match says "0 of M values match. Clear the search to see them all."; Esc or Clear shows everything again. (It needs JavaScript.) A family copied as real product data shows a yellow "Demo value" (or "Demo file") mark on each value still copied from the demo.
30. A draft, "Batch" and "Economic operator", each with its "Change". Then, on a model's Batches tab, "Add batch" with "Start from" a copy of an earlier batch.
   **Expected:**
   - the Batch change offers the model's batches only ("Only while the battery is a draft… for another model, remove the draft and create it again."); the operator change offers the full list; neither is offered once the battery is published;
   - a copied batch brings its values and documents, and the page says to check them; if its year and site are taken, no batch is added and the page says why.
31. A published battery, Change status: "Correct the values" (a mistyped value, or a value that changed after a repair).
   **Expected:** the status stays, the changed value gets a new version, and there is no "Repaired" choice anywhere. The cluster admin's status window has no "Correct the values".
32. A new passport made from a remanufactured battery: on its draft, "Add an earlier passport…" (it lists batteries of the same customer with the same status that are waiting), then "Remove" beside one.
   **Expected:** "Added. Its passport becomes inactive when this one is published."; the draft says "Also made from … Their passports become inactive too."; "Remove" takes it off. Publishing makes every earlier passport inactive. Removing the passport (step 25) takes every earlier passport of it with it.
33. Users: two accounts that share one address (older data can have them), or an address typed in other capitals.
   **Expected:** one account per address, capitals not counted; "Add user" refuses an address that has an account. For two accounts with one address, the person uses the newest e-mail they were sent; don't delete either account or change either address on the Users page.
34. Open `/admin/leftover-files` (no menu link).
   **Expected:** a list of files the database still stores but nothing in the app points to; it only lists, and deletes nothing. Look at each file's date before anyone removes it.
35. The economic operator's page (#7) and the manufacturing site's page (#12): the identifier.
   **Expected:** the fixed start `iso6523-actorid-upis::0060:` is shown; you type the 9-digit DUNS number and the start is added for you; any other form is kept whole.

## 5. Market surveillance: `demo.msa@example.test`

1. Registry.
   **Expected:** every published battery, the invalid and marked ones included.
2. DEMO-C7M-0001's detail page.
   **Expected:** "Condition and use", "Dismantling and safety", "Test reports" and "Live values", then the public sections; no Modules tab. "Test reports" lists #7, #12, #13 and #29.
3. DEMO-C7M-0003.
   **Expected:** invalid, with the reason "Demo: wrong carbon footprint figures".
4. On an active passport's detail page, on the "Condition and use" tab, press Mark as invalid…, give a reason, then confirm ("Continue", then "Yes, mark it").
   **Expected:**
   - the public page says invalid;
   - no Undo for market surveillance (only the team undoes it);
   - the battery takes no new versions, status changes or live values.
5. Any battery page address (`/admin/batteries/…`, `/cluster-admin/batteries/…`).
   **Expected:** Not allowed.

## 6. Notified body, Commission and the legitimate-interest roles

For each account, open the Registry and DEMO-C7M-0001's detail page.

| Account | Expected tabs before the public sections | "Dismantling and safety" lists |
|---|---|---|
| `demo.notified-body@example.test` | Dismantling and safety, Test reports | Materials, dismantling, part numbers, spare parts, safety measures |
| `demo.commission@example.test` | Dismantling and safety, Test reports | Materials, dismantling, part numbers, spare parts, safety measures |
| `demo.repair@example.test` | Dismantling and safety | Materials, dismantling, part numbers, spare parts, safety measures |
| `demo.recycling@example.test` | Dismantling and safety | Materials, dismantling, safety measures |
| `demo.treatment@example.test` | Dismantling and safety | Safety measures |

**Expected for all five:**
- the Registry lists every published battery;
- no "Condition and use", "Live values" or Modules tab;
- `/help` shows "What your account adds", naming exactly these values;
- a restricted document (e.g. the dismantling manual) downloads only for the roles whose tab lists it.
- a public document kept in the app downloads for anyone once the battery is published; before that, only for the team.

## 7. The API

Use the tokens copied after the reset, on `/help/api`'s workbench or with any HTTP client (`Authorization: Basic <base64(token:)>`, as `/help/api` shows).

1. demo-north's "Read" token, `GET /api/external/v1/clusters`.
   **Expected:** demo-north only.
2. The same token, `GET /api/external/v1/batteries/<a demo-south battery ID>`.
   **Expected:** refused.
3. The same token, `POST /api/external/v1/batteries/<DEMO-C7M-0001's battery ID>/live-values`.
   **Expected:** refused (read only).
4. demo-north's "Read and write live values" token, the same POST with a state of charge.
   **Expected:** saved. The live value history shows it.
5. The same token, `POST /api/external/v1/uploads?preview=true` with the help's upload file.
   **Expected:** the check lists the state of charge (#63) as saved (or "kept in the history only" when it is older than the saved reading), and nothing is saved. Add `"reason": "repair"` to the entry: it is refused, "a repair isn't a status change; leave reason out, and if a value changed, the team corrects it with "Correct the values" on the battery's page". Add a status instead: "status changes are made on the battery's page".
6. The demo data's "Demo team (full access)" token: `GET /api/external/v1/batches`, then `POST /api/external/v1/batteries` with `"batterySerialNumber": "DEMO-SPARE-0001"`.
   **Expected:** a new draft demo battery with that released ID. The same with a serial number that isn't released is refused.
   A demo token on a battery that isn't demo is answered as an unknown ID, and no change is accepted.
7. `GET /api/passports` with a cluster token.
   **Expected:** refused (team only).
8. `GET /api/external/v1/batteries/<a demo battery ID>` with any token, and `GET /api/passports/<ID>/verify`.
   **Expected:** `signatureVerified: true` and `signatureReason: null`. After a key change: false with "Signed with a key this site doesn't know.".
9. `POST /api/external/v1/uploads` for a published battery, then the same for a battery that holds a change back.
   **Expected:** each battery has `passport: { outcome, version, blocking }`: "new version", "nothing changed" or "held back". With demo-north's authorisation taken away, a cluster token's POST of a live value is 403 with the line.
10. Any call for a removed battery.
   **Expected:** 410 with "This battery's passport no longer exists. It was removed after the battery was recycled or exported."
11. A token that may write live values: `POST …/live-values` with `stateOfChargeSoC`, `numberOfChargingCycles` and `numberOfDischargingCycles`; then once with `timeSpentInExtremeTemperaturesAboveBoundary`.
   **Expected:** the first three are saved (#63, E23, E24); the extreme-temperature time is answered "ignored: the extreme-temperature times (E1–E4) are no longer kept, so this value was left out". `GET …/values?path=E1` says "Not an attribute of the passport."
12. `GET …/batteries/<ID>/paths`, find #21 and #92.
   **Expected:** the API's `name` is still "Battery mass" and "Information on accidents" (an integration's contract); the pages say "Battery weight" and "Negative events (such as accidents)". The key and the number are the same.

## 8. The live site: no demo data

The team's own account, on a site with `ENABLE_DEMO_DATA=false`. Trial batteries are test IDs on the real product families. Don't press "Clear demo data" while real test batteries are there that you want to keep: it removes test IDs and test batteries too.

1. **The first log-in on a new database.** With `FIRST_TEAM_ACCOUNT_EMAIL` set to your address and `FIRST_TEAM_ACCOUNT_PASSWORD` to a temporary password (at least 12 characters), open the log-in page and log in with them.
   **Expected:** the temporary password logs in to the "set a new password" step; after you choose a password of at least 12 characters you are on the team's pages. Then delete `FIRST_TEAM_ACCOUNT_PASSWORD`.
2. **The lock.** Type a wrong password for a test account, 11 times, from one network.
   **Expected:** the right password is then refused from that network with "Invalid email or password. Try again later.", but logs in from another network (a phone on mobile data). A temporary password set by an admin works while the lock is on: it logs in, and choosing a new password unlocks the account at once.
3. **Load the product data.** Battery families, "Load product data from Excel". Choose the filled workbook and its files, press **Check**.
   **Expected:** a list of what would be saved, and every problem by sheet, row and column. Nothing is saved yet. A problem names the workbook's own row, which can differ from the page's name ("Models, Battery mass, …" is "Battery weight" on a model's page).
4. **Fix and load.** Correct the workbook until the check says "No problems", then press **Load**.
   **Expected:** the family, its models, batches, site, operator, hazardous substances and documents are on their pages, with the workbook's values and no demo example.
5. **Again.** Press Check with the same workbook.
   **Expected:** "Nothing to load". Change one cell: the check shows that one change.
6. **A missing document.** Leave one named file out.
   **Expected:** it is listed under "Documents still to come" and doesn't stop the load.
   **A public document as a file.** On "Documents and links", write the name of a PDF in the EU declaration of conformity row and send the file with the workbook.
   **Expected:** the check shows "File … (a PDF, …)" for that row and "Web link …" for the link rows. After publishing a battery, a visitor opens the declaration from the public page without logging in. Text such as `TBD`, `to follow` or `scania.com` in a public row is a problem that stops the load, naming the cell; only a whole https:// address or the name of a PDF, PNG or JPEG file (ending in .pdf, .png, .jpg or .jpeg) is accepted there. The name of a file you didn't send is listed under "Documents still to come".
7. **The model's serial number format.** It comes with the workbook's load; open a model's page and see it (or set it there, for example `VPC8C05s-#####`). In the workbook, change one model's format and check: the check shows the old and the new format and how many batteries don't fit. Then, on Battery IDs, release `VPC8C05s-00001`, then `VPC8C05S-00001`, then a serial of another model.
   **Expected:** the first is released with its small letter; the second is refused as the same serial number; the third is refused and the format is named.
   In the same check: two columns with one heading, or a filled column without a heading, are each a problem line; a later model's empty recycled-content share is marked "taken from Core800" (write `none` if it has none); with a published battery on the family, a block "Published passports change" says how many new versions the load gives.
8. **A test battery.** Release a test ID ("Test IDs"), make a battery of a real model with it, upload its readings, publish it. Open its address as a visitor, typed three ways.
   **Expected:** the same public page every time, with the "Test passport" tag; the ID keeps the small letter of the serial.
9. **The use notice.** Log in as a reader who sees restricted data (market surveillance, notified body) and open a published battery's detail page twice.
   **Expected:** the notice is next to the restricted data; the team's audit log, filter "Restricted data opened", has one line for the day.
10. **Tokens.** Clusters tab, API tokens, create a token for one cluster.
    **Expected:** only "Read" and "Read + write".
11. **The look.** In the browser's developer tools, open the Network and Console tabs and move through the home page, a passport and a team page.
    **Expected:** every request goes to the site itself; no policy message.
12. **One version per load.** With a published battery on the family, change a model's mass and replace a document in the workbook, press **Check**, then **Load**.
    **Expected:** the check's block "Published passports change" says each published battery gets one new version, made after the whole load is saved. After the load the battery's passport has one new version (not one per change) with the new mass and the document. If a load ever stops part way, the battery stays on its version with "Saved changes are waiting" until you load the workbook again (every load also publishes the waiting changes of the batteries it reaches) or press "Publish the waiting changes" on its page.
13. **Near matches.** On the home page, not logged in, type the first three or more characters of a real serial number, then a piece from its middle. Then log in as the team and type a piece of a battery ID.
    **Expected:** the first gives "Did you mean" with at most three serial numbers that start with it; the middle piece gives nothing; as the team, the piece of the battery ID gives the batteries the Registry lists, at most three.

14. **Right after updating: the Core workbook.** Before any status change, open a published Core battery's page, then download the empty workbook (it has the EU's new rows), fill them for Core, **Check** and **Load**.
    **Expected:** before the load the battery says "No status change can be made now" and names what is missing (the site's city and country, the batch label, the new values, the voltages' test temperatures); after the load it has one new version and "Change status" is offered again. If the check says "N published batteries of Core800 keep their version until these are filled in", it names what to fill in; the load still saves.
15. **The batch label.** Make a batch for a model with a serial number format, at a site with a country.
    **Expected:** the batch has a label such as VPC8C05-SWE-2026 (the format's start, the country in three letters, the year). Correct the country later: the label stays. Type your own: it is refused only if another batch of the model has it.
16. **A save that would leave published passports short.** On a published battery's model, empty a voltage's test temperatures and save. In the workbook, give the model a critical raw material that isn't on the EU's list and press **Check**.
    **Expected:** the page refuses the save, naming what would be missing; fill in the part too, or keep the value as it was. The check shows the raw material as a problem at its cell. Internal resistance is typed in ohms with decimals (45 milliohm is 0.045) and shows as typed.
17. **The EU format card.** On a battery's page, find "EU format".
    **Expected:** it says whether the passport as the EU registry reads it passes the EU's checks, and what it lacks if not. It may also say "Sent in part": one spare-parts document is sent (#46, or #47 when there is no #46), and the other says it wasn't. After a status change it says "Left out of the EU view": the model's power, internal resistance, round-trip efficiency and expected lifetime in cycles are the model's starting values, so they aren't sent until the battery has its own. A battery published earlier keeps the EU view it had.
18. **The EU registry's token** (only where the four `EU_REGISTRY_` settings are set, with a token from the project owner). Ask a battery's address for data with `Authorization: Bearer <token>`; then with an expired token, and with an API token.
    **Expected:** the valid token gets the four EU views in one object; the expired one gets 401; the API token gets 401. Nobody gets the public part by mistake.
19. **A public document uploaded on a page.** On a batch's page, the EU declaration of conformity field: "Upload a new file" with a small PDF. Then try an SVG, and a file over 10 MB.
    **Expected:** the page says the file is uploaded and shows the app's address, the file's name, size and who uploaded it, with "Open the file". The SVG and the large file are refused with a reason. Publish a battery of that batch (or give a published one a new version) and open the public page in a private window, not logged in: the declaration opens from its link. The same address opened before a published passport uses it asks for a log-in.

## Report

Use the bug report template in `docs/qa-test-pack.md`, with the account, battery, page address, screen width and browser.
