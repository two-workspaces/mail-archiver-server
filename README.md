# Deploy and Host Mail-Archiver on Railway

[![Deploy on Railway](https://railway.com/button.svg)](https://railway.com/deploy/mail-archiver-server?referralCode=sLjDXb&utm_medium=integration&utm_source=button&utm_campaign=mail-archiver-server)

[Mail-Archiver](https://github.com/s1t5/mail-archiver) is an open-source email archive: it copies the mail of your IMAP and Microsoft 365 accounts into its own database, keeps it when the original is deleted, and lets you search, read, export and restore it from the browser. This template runs the official image, pinned to release 2612.1, with a private Postgres, and generates every secret.

## About Hosting Mail-Archiver

- **No default login.** Upstream ships with a password that is printed in its documentation. Here one is generated for your deployment, Mail-Archiver asks you to replace it at the first sign-in, and there is no public sign-up.
- **Mailbox passwords are encrypted.** Mail-Archiver can encrypt the stored passwords of your mailboxes with a key kept outside the database, but starts without one. Here the key is generated, and the service won't start with a different key than the one it was set up with.
- **Fits a 1 GB service.** Big attachments are what makes Mail-Archiver run out of memory. The template sizes .NET, the export batches and the number of messages opened at once to the memory limit of the service. More memory means more at once.
- **Real visitor addresses.** Mail-Archiver allows five sign-in attempts in ten minutes per address. Behind Railway's proxy that would count everybody as one; here each visitor is counted, and an address made up by the sender is ignored.
- **Nothing private in the logs.** Upstream logs the subject, sender and recipients of each archived message. Here those parts of the app only log problems.
- **A clear page instead of a crash loop.** With too little memory, a missing volume, a wrong variable, a changed key or a database that refuses the password, the domain says what to fix.

## Common Use Cases

- Keeping a searchable copy of mail that is deleted from the mailbox, by you or by a retention rule
- Archiving the mailbox of somebody who leaves, then closing the account
- Moving to another mail provider without losing the old mail
- One place to search several accounts, with access per user

## Dependencies for Mail-Archiver Hosting

- PostgreSQL (included)
- A mailbox reachable over IMAP, or a Microsoft account

### Deployment Dependencies

- [Mail-Archiver on GitHub](https://github.com/s1t5/mail-archiver)
- [Mail-Archiver documentation](https://s1t5.github.io/mail-archiver/)
- [Official image](https://hub.docker.com/r/s1t5/mailarchiver)
- [Template source on GitHub](https://github.com/two-workspaces/mail-archiver-server)

### Implementation Details

**Sign in.** When the deploy is done, open the Mail-Archiver service's domain and sign in as `admin` with `Authentication__Password` from the service's **Variables** tab. Choose your own password when asked; the generated one stops working. Turn on two-factor sign-in under your user name.

**Add a mailbox.** Under **Mail Accounts**, add the IMAP server, user name and password. Gmail needs an [app password](https://s1t5.github.io/mail-archiver/GmailBestPractices/), Outlook.com signs in [with a code](https://s1t5.github.io/mail-archiver/MSA_Outlook_Setup/), and Microsoft 365 needs an [app registration](https://s1t5.github.io/mail-archiver/AZURE_APP_REGISTRATION_M365/). The first sync starts by itself. After that, mailboxes are checked every 15 minutes (`MailSync__IntervalMinutes`).

**Deleting from the mailbox is your choice.** Mail-Archiver only reads your mailbox, unless you set a number of days after which archived mail is deleted there. Check the archive before you turn that on.

**Lost password.** Set `Authentication__Username` to a new name and `Authentication__Password` to a new password, and redeploy: that creates another administrator, who can reset the first.

**Keep a copy of `Security__CredentialEncryptionKey`.** Without it the mailbox passwords can't be read, and you have to enter each again. The archived mail itself isn't encrypted by it.

**Memory.** Mail-Archiver needs at least 1 GB, so the Free plan is too small and shows a page that says so. In tests on Railway with 1 GB, Mail-Archiver synced messages of 25 MB, exported a mailbox full of them and served eight people opening them, all at the same time, without an error; its own memory peaked near 0.6 GB. Opening large messages took 2 to 6 seconds then, because at 1 GB only two are handled at once. The makers of Mail-Archiver recommend 2 GB, and with messages far over 25 MB you should follow that: raise the limit under the service's settings, and the template uses it.

**Cost.** At rest, Mail-Archiver uses about 0.12 GB and Postgres 0.05 to 0.2 GB, roughly $2 to $4 a month at Railway's $10 per GB. During the first sync and big exports Linux also fills memory with file cache, which Railway bills: both services then sit near their limit. Setting both to 1 GB under **Settings, Resource limits** caps that at about $20 a month, if they were busy all the time. CPU, volume storage ($0.15 per GB) and traffic come on top.

**Storage.** Mail is kept in Postgres, each attachment once. The test archive of 4,000 messages took 1.1 GB. The size of a volume depends on your Railway plan and can be raised under the Postgres volume's settings.

**Big exports and imports.** A finished export waits on the service's own disk, not on the volume: download it before the next redeploy. The same goes for a running import.

**Backups.** The archive is in Postgres: turn on [volume backups](https://docs.railway.com/volumes/backups) for its volume, and for the small volume of Mail-Archiver, which holds the keys of the sign-in cookies.

**More settings.** Every option in [Mail-Archiver's documentation](https://s1t5.github.io/mail-archiver/Setup/) works as a service variable: sign-in with OpenID Connect, the read-only API, the MCP server, keeping the original messages. A number or switch that can't be read is named on the page instead of stopping the service.

**Custom domain.** Add it to the Mail-Archiver service in Railway; nothing else has to change.

**Upgrades.** The database migrates itself at the next start. Make a backup first.

- Keep one replica: the volume can only be attached to one, and two would archive the same mail twice.
- This is an independent community template, not made or endorsed by the Mail-Archiver project. Mail-Archiver is licensed under GPL-3.0; this template's own files are MIT licensed. Archiving other people's mail can need their consent or a legal basis.

## Why Deploy Mail-Archiver on Railway?

Railway is a singular platform to deploy your infrastructure stack. Railway will host your infrastructure so you don't have to deal with configuration, while allowing you to vertically and horizontally scale it.

By deploying Mail-Archiver on Railway, you are one step closer to supporting a complete full-stack application with minimal burden. Host your servers, databases, AI agents, and more on Railway.
