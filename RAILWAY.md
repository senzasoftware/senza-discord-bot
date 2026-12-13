# Railway deployment

This bot serves the private key panel at `/panel` and the existing verification endpoint at `/api/verify`.

## Deploy

1. Put this project folder in a **private** GitHub repository. Do not add `NiceTryBotDatabase.db`, `.env`, or logs to Git.
2. In Railway, create a service from that repository. If the repository root is the parent folder, set the service Root Directory to `Nice try bot` so Railway finds this `Dockerfile` and project file.
3. Add a Railway Volume to the service with mount path `/data`.
4. Before starting the bot with the `/data` database setting, upload the database copy you have confirmed contains the live keys. Stop the service while uploading to avoid writes during the copy. From a terminal linked to the Railway project, use:

   ```powershell
   railway volume files upload "C:\path\to\NiceTryBotDatabase.db" /NiceTryBotDatabase.db
   ```

5. Add these variables in the Railway service settings:

   | Variable | Value |
   | --- | --- |
   | `DATABASE_PATH` | `/data/NiceTryBotDatabase.db` |
   | `DISCORD_BOT_TOKEN` | A newly rotated Discord bot token |
   | `PANEL_USER_1` / `PANEL_PASSWORD_1` | Your unique login and a random password of at least 12 characters |
   | `PANEL_USER_2` / `PANEL_PASSWORD_2` | Your friend's separate login and a different random password of at least 12 characters |

   Railway supplies `PORT`; the bot listens on that port. Do not set `ALLOW_CREATE_DATABASE` for the migration. When `DATABASE_PATH` is set and the uploaded database is missing, startup stops instead of silently creating an empty database.

6. Deploy, open the Railway-generated domain followed by `/panel`, and sign in with one of the two logins. Railway terminates HTTPS in front of the service; the panel cookie is marked `Secure` when forwarded HTTPS is detected.

Keep an offline backup of the SQLite file. Use one Railway replica for this SQLite database; do not run multiple instances against the same file.

## Discord welcome

Enable **Server Members Intent** in the Discord Developer Portal under **Bot**. The welcome destination defaults to channel `1571516841304653924`. Set `WELCOME_CHANNEL_ID` in Railway to use another text channel or set it to `0` to disable automatic welcome messages.

The welcome channel needs **View Channel** and **Send Messages**. Grant **Embed Links** for the card and **Attach Files** for the banner. Authorized staff can use `/welcome status` to check the destination and permissions, and `/welcome preview` to see the message privately.

Set `WELCOME_RULES_CHANNEL_ID`, `WELCOME_VERIFY_CHANNEL_ID` and `WELCOME_SUPPORT_CHANNEL_ID` as needed. The rules button otherwise uses the server's Discord rules channel. Buttons only appear for destinations the member can see in the same server.

## Important credential note

The original source had a Discord bot token embedded in `Program.cs`. This version removes that fallback and requires `DISCORD_BOT_TOKEN` from Railway Variables. Rotate the old token in the Discord Developer Portal before deploying, since it should be treated as exposed.
