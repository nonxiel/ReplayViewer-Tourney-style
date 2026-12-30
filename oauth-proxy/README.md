# ReplayViewer (tourney style) — osu! API v2 OAuth Proxy

This Cloudflare Worker keeps your `OSU_CLIENT_SECRET` safe on the server so users of the desktop app can simply click **Login with osu!** and authorize in their browser (no client secret inside the `.exe`).

## Setup (4 Steps)

1. Go to `https://osu.ppy.sh/home/account/edit#oauth` and create a **New OAuth Application**:
   - **Application Name:** `ReplayViewer (tourney style)`
   - **Application Callback URL:** `http://127.0.0.1:7270/`
   - Copy the generated **Client ID** and **Client Secret**.

2. In this folder, log in to Cloudflare and store your secrets:
   ```bash
   npx wrangler login
   npx wrangler secret put OSU_CLIENT_ID
   npx wrangler secret put OSU_CLIENT_SECRET
   ```

3. Deploy the Worker:
   ```bash
   npx wrangler deploy
   ```
   Copy the deployed URL (e.g. `https://replayviewer-oauth-proxy.<your-subdomain>.workers.dev`).

4. Paste that URL into **Setup -> osu! Account (API v2)** inside ReplayViewer (or set it as the default `OAuthProxyUrl` before publishing) and click **Login with osu!**.

> ReplayViewer (tourney style) is an unofficial community tool and is not affiliated with, endorsed by, or sponsored by ppy Pty Ltd.
