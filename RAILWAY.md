# Railway deployment

This bot serves the private Discord-OAuth2 key panel at `/panel` and the verification endpoint at `/api/verify`.

## Deploy

1. Put this project folder in a **private** GitHub repository. Do not add `NiceTryBotDatabase.db`, `.env`, or logs to Git.
2. Attach a Railway Volume to the service with mount path `/data`.
3. Upload the live database containing all keys before setting `DATABASE_PATH`:

   ```powershell
   railway volume files upload "C:\Users\senza\Downloads\nice_try_bot\Nice try bot\bin\Release\net8.0\NiceTryBotDatabase.db" /NiceTryBotDatabase.db
   ```

4. Set these variables on the Railway service:

   | Variable | Value |
   | --- | --- |
   | `DATABASE_PATH` | `/data/NiceTryBotDatabase.db` |
   | `DISCORD_BOT_TOKEN` | Your Discord bot token |
   | `DISCORD_CLIENT_ID` | Discord Application / Client ID |
   | `DISCORD_CLIENT_SECRET` | Discord OAuth2 Client Secret |
   | `ALLOWED_PANEL_DISCORD_IDS` | Comma-separated Discord IDs allowed in `/panel` (`272526440824832000,1420498394329124894`) |
   | `RESELLER_API_KEY` | Shared secret for the reseller panel; enables `POST /api/partner/generate` (header `X-Reseller-Key`). Must match `RESELLER_API_KEY` on the `senza-reseller-panel` service. |

5. In the Discord Developer Portal -> **OAuth2 -> Redirects**, add:
   `https://<your-railway-domain>/panel/callback`
6. Open `https://<your-railway-domain>/panel` and sign in with either authorized Discord account.

## Reseller panel integration

The reseller panel (`senza-reseller-panel`) mints real keys through this bot's partner API:

- `POST /api/partner/generate` with header `X-Reseller-Key: <RESELLER_API_KEY>` and JSON `{ "product": "Emu", "duration": "Day", "quantity": 1, "notes": "", "resellerName": "Blacklisted.wtf" }`
- The bot validates the shared secret, product/plan, and quantity (1-25), then creates the keys in its own SQLite database with `KeyService.GenerateUniqueCode` / `GenerateKeyWithCode` (`CreatedByName` = reseller name, `ResellerKey = 1`) and returns `{ "ok": true, "keys": ["Senza-Day-1234"] }`.
- Reseller keys validate in `/api/verify` without being claimed by a Discord account and without the Customer role. Keys generated from the bot panel or `/generatekey` keep the existing Customer-role/claim requirement (`Key valid, but need customer role.`).
- Keys are visible immediately in `/panel` and in the reseller's own panel. If `RESELLER_API_KEY` is unset the endpoint answers `503`; wrong/missing header answers `401`; frozen keys answer `503`.
