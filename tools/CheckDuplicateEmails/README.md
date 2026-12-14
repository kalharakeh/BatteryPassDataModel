# CheckDuplicateEmails: the check before addresses become unique

From this update the app keeps one account per e-mail address (decision 138, point 5). At start it makes a unique
index on `users.email` that ignores capitals, as the app compares addresses. If two or more accounts already share an
address, the app still starts: it logs one warning naming the addresses and makes no index, and each account still
signs in as before.

This tool lists those addresses before the update. It only reads the `users` collection and changes nothing; it never
prints passwords or tokens.

From the repository root in PowerShell:

    .\tools\CheckDuplicateEmails\check-duplicate-emails.ps1 -Database <the app's database name>

It asks for the app's MongoDB connection string and keeps it only in that window. The answer is either
"No two accounts share an e-mail address" or one line per shared address with each account's address as stored.
Don't delete either account on the Users page and don't change either address: both steps work by address, ignoring
capitals, so deleting one account also removes the other's memberships and guest access, and changing an address moves
them. Tell the manager, who will give a backed-up step that works by account id (`_id`). Once each address has one
account, run the check again and restart the app: the index is made at the next start.
