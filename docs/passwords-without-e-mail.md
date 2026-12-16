# Passwords without e-mail

From decision 144 (16 December 2026) Battery Pass sends **no e-mails at all**. Passwords are handled by hand, and this is
the only way. (It replaces the Power Automate set-up that used to mail reset and invitation passwords.)

## Someone forgot their password

1. On the log-in page, "Forgot password?" shows "Forgot your password? E-mail us and we'll set a temporary one for you."
   and the link "E-mail a password request". It opens the person's own mail program with a ready message to the password
   helper: subject "Battery Pass: please reset my password", text "Please reset the Battery Pass password for: " and the
   address they typed in the log-in box.
2. An admin opens the person's row: the team on Admin, Users (anyone); a customer admin on their Users page (only people
   of their own customers who have no role across the app), presses **Reset password** and confirms ("Reset …'s
   password? Their current password stops working."). The app makes the temporary password; nobody types one.
3. The row shows the temporary password **once**, in place, without reloading the page, with a copy button and the line "Give this temporary password to …
   It works until … (UTC); at the next log-in they choose their own." It is never stored as text (only its hash), never
   logged and never shown again; if it gets lost, set a new one.
4. The person's old password stops working at once, and their open sessions end. The temporary password works for
   **7 days**, even while the account is locked. At the next log-in they must choose their own password (at least 12
   characters).

The audit log says "Temporary password set", with who set it and for whom, never the password. Nobody sets a temporary
password for their own account: their own password is changed on the Account page.

## New users and guests

"Add user" (team or customer admin) and "Give guest access" for a new address make the account with a one-time password
that works for 7 days. The page shows it once: "Give this one-time password to … It works until … (UTC); at the first
log-in they choose their own." Until the person logs in, their row offers **Make a new one-time password**, shown the same
way; the earlier one stops working. Both show in place: in the add window, or in the person's row, without reloading the
page (with JavaScript off, the next page shows them once instead).

Giving an account access across the app for the first time makes a new temporary password the same way (someone else
may know the old one), shown once after saving.

## Hand-overs

No e-mail: the receiving customer's admins see a waiting hand-over in their battery list (Admin, Batteries, "Waiting for
you") when they log in.

## The first team account, and a team admin who forgot their password

Both are done with Elastic Beanstalk **environment properties** (Configuration, Updates, monitoring and logging, Edit,
Environment properties). Saving them restarts the app.

**A new, empty database** (no team account yet):

1. Add `FIRST_TEAM_ACCOUNT_EMAIL` = the first team member's address, and `FIRST_TEAM_ACCOUNT_PASSWORD` = a temporary
   password you make up (at least 12 characters). Save.
2. At its start the app makes the team account with that temporary password. It works for 7 days; at the first log-in
   the person chooses their own password.
3. Then **delete `FIRST_TEAM_ACCOUNT_PASSWORD`** from the environment properties and save. (`FIRST_TEAM_ACCOUNT_EMAIL`
   may stay: once a team account exists it does nothing.)

**The only team admin forgot their password** (nobody else can set a temporary password for them):

1. Add three environment properties: `FIRST_TEAM_ACCOUNT_EMAIL` = that admin's address, `FIRST_TEAM_ACCOUNT_PASSWORD` =
   a new temporary password (at least 12 characters), and `TEAM_ACCOUNT_RECOVERY` = `true`. Save.
2. At its start the app sets that temporary password on the team account with that address (only on a team account;
   any other account is left alone). The old password stops working. The temporary password works for 7 days; at the
   next log-in the admin chooses their own.
3. Log in, choose your own password, then **delete `TEAM_ACCOUNT_RECOVERY` and `FIRST_TEAM_ACCOUNT_PASSWORD`** and save.
   Until they are gone, the start-up log warns at every start: "remove the recovery settings".

A restart with the same `FIRST_TEAM_ACCOUNT_PASSWORD` value does not set it again (the app keeps a hash of the value it
last set), so the password the admin chose stays. A different value sets a new temporary password once. The password is
never written to the log; the audit log says "Temporary password set at start (recovery)" with the address, never the
password.

## Settings

| Setting | Default | What it does |
| --- | --- | --- |
| `PASSWORD_HELP_EMAIL` (or `BatteryPass:PasswordHelpEmail`) | `kassem.al-harakeh@ib.scania.com` in `appsettings.json` | Where "Forgot password?" writes to. Empty or not one plain address: the page says "Ask your Battery Pass administrator to set a temporary password for you." |
| `FIRST_TEAM_ACCOUNT_EMAIL` | not set | The first team account's address on an empty database, or, with recovery, the team account to recover. |
| `FIRST_TEAM_ACCOUNT_PASSWORD` | not set | Its temporary password (at least 12 characters). Delete it once used. |
| `TEAM_ACCOUNT_RECOVERY` | not set | `true`: set `FIRST_TEAM_ACCOUNT_PASSWORD` on the existing team account named above. Delete it once used. |

`POWER_AUTOMATE_RESET_WEBHOOK_URL`, `POWER_AUTOMATE_RESET_WEBHOOK_SECRET` and `PASSWORD_RESET_APP_NAME` are no longer read;
delete them from the Elastic Beanstalk environment properties (left there, they are ignored).

Passwords given before the update keep working until they expire: an open invitation's one-time password, or a reset
password that was mailed.
