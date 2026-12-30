/**
 * ReplayViewer (tourney style) — osu! API v2 OAuth Proxy (Cloudflare Worker)
 *
 * Keeps your OSU_CLIENT_SECRET off the public desktop .exe.
 * Required Worker secrets/vars:
 *   OSU_CLIENT_ID      (plain var or secret)
 *   OSU_CLIENT_SECRET  (secret — NEVER commit or put in the desktop app)
 */

const ALLOWED_REDIRECT_URIS = new Set([
  "http://127.0.0.1:7270/",
  "http://localhost:7270/",
]);

const OSU_TOKEN_URL = "https://osu.ppy.sh/oauth/token";

function json(body, status = 200) {
  return new Response(JSON.stringify(body), {
    status,
    headers: {
      "Content-Type": "application/json",
      "Access-Control-Allow-Origin": "*",
      "Access-Control-Allow-Methods": "GET, POST, OPTIONS",
      "Access-Control-Allow-Headers": "Content-Type",
    },
  });
}

export default {
  async fetch(request, env) {
    if (request.method === "OPTIONS") {
      return new Response(null, {
        status: 204,
        headers: {
          "Access-Control-Allow-Origin": "*",
          "Access-Control-Allow-Methods": "GET, POST, OPTIONS",
          "Access-Control-Allow-Headers": "Content-Type",
        },
      });
    }

    const url = new URL(request.url);

    if (request.method === "GET" && url.pathname === "/config") {
      if (!env.OSU_CLIENT_ID) {
        return json({ error: "OSU_CLIENT_ID is not configured" }, 500);
      }
      return json({ client_id: String(env.OSU_CLIENT_ID) });
    }

    if (request.method === "POST" && url.pathname === "/token") {
      if (!env.OSU_CLIENT_ID || !env.OSU_CLIENT_SECRET) {
        return json({ error: "OAuth credentials are not configured" }, 500);
      }

      let body;
      try {
        body = await request.json();
      } catch {
        return json({ error: "Invalid JSON body" }, 400);
      }

      const code = typeof body.code === "string" ? body.code.trim() : "";
      const redirectUri = typeof body.redirect_uri === "string" ? body.redirect_uri.trim() : "";

      if (!code) return json({ error: "Missing code" }, 400);
      if (!ALLOWED_REDIRECT_URIS.has(redirectUri)) {
        return json({ error: "Disallowed redirect_uri" }, 400);
      }

      const resp = await fetch(OSU_TOKEN_URL, {
        method: "POST",
        headers: {
          "Content-Type": "application/x-www-form-urlencoded",
          Accept: "application/json",
        },
        body: new URLSearchParams({
          client_id: String(env.OSU_CLIENT_ID),
          client_secret: String(env.OSU_CLIENT_SECRET),
          code,
          grant_type: "authorization_code",
          redirect_uri: redirectUri,
        }),
      });

      const data = await resp.text();
      return new Response(data, {
        status: resp.status,
        headers: {
          "Content-Type": "application/json",
          "Access-Control-Allow-Origin": "*",
        },
      });
    }

    if (request.method === "POST" && url.pathname === "/refresh") {
      if (!env.OSU_CLIENT_ID || !env.OSU_CLIENT_SECRET) {
        return json({ error: "OAuth credentials are not configured" }, 500);
      }

      let body;
      try {
        body = await request.json();
      } catch {
        return json({ error: "Invalid JSON body" }, 400);
      }

      const refreshToken = typeof body.refresh_token === "string" ? body.refresh_token.trim() : "";
      if (!refreshToken) return json({ error: "Missing refresh_token" }, 400);

      const resp = await fetch(OSU_TOKEN_URL, {
        method: "POST",
        headers: {
          "Content-Type": "application/x-www-form-urlencoded",
          Accept: "application/json",
        },
        body: new URLSearchParams({
          client_id: String(env.OSU_CLIENT_ID),
          client_secret: String(env.OSU_CLIENT_SECRET),
          grant_type: "refresh_token",
          refresh_token: refreshToken,
        }),
      });

      const data = await resp.text();
      return new Response(data, {
        status: resp.status,
        headers: {
          "Content-Type": "application/json",
          "Access-Control-Allow-Origin": "*",
        },
      });
    }

    return json({ error: "Not found" }, 404);
  },
};
