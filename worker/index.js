// RE:CORD 결제 서버 (Cloudflare Worker) - 13강 2.9 영수증 서버 검증
//
// 게임 파일(web/)은 그대로 보내 주고, /api/* 요청만 이 코드가 처리함.
// 한 Worker 안에 두 역할이 있음 (실제 서비스에서는 서로 다른 회사의 서버)
//   1) /api/pay    더미 결제 서버 : 결제를 승인하고 "영수증"을 서명해서 발급
//   2) /api/verify 우리 서버      : 영수증 서명이 진짜인지 확인 → 맞을 때만 지급 + 구매 기록
//
// 게임(클라이언트)은 purchases 를 읽기만 할 수 있고 쓰지 못함 (Firebase 규칙).
// 쓰기는 서비스 계정 권한을 가진 이 서버만 가능 → 클라이언트를 고쳐도 결제 없이 상품을 못 받음
//
// 필요한 설정 (Cloudflare 대시보드 > Worker > Settings > Variables and Secrets, 4개 모두 Type = Secret)
//   FIREBASE_API_KEY  웹 API 키 : 로그인 토큰이 진짜인지 확인할 때 사용
//   FIREBASE_DB_URL   Realtime Database 주소 (끝에 / 없이)
//   PAY_SECRET        영수증 서명 키. 아무 긴 문자열 (게임 코드에는 절대 넣지 않음)
//   SERVICE_ACCOUNT   Firebase 서비스 계정 키 JSON 파일 내용 전체

// ---------- 상품 목록 : 가격과 지급량은 서버가 정함 (클라이언트가 보낸 값은 믿지 않음)
const PRODUCTS = {
  coin_300: { title: "코인 300개", price: 1300, type: "consumable", coins: 300 },
  no_ads:   { title: "광고 제거",  price: 3300, type: "nonconsumable", coins: 0 },
};

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    if (!url.pathname.startsWith("/api/")) return env.ASSETS.fetch(request);   // 게임 파일
    if (request.method === "OPTIONS") return json({}, 204);
    if (url.pathname === "/api/health") return health(env);       // 설정 점검 (브라우저로 열어 보기)
    if (request.method !== "POST") return json({ error: "POST only" }, 405);

    try {
      const body = await request.json();
      if (url.pathname === "/api/pay") return await pay(body, env);
      if (url.pathname === "/api/verify") return await verify(body, env);
      return json({ error: "not found" }, 404);
    } catch (e) {
      return json({ error: String(e.message || e) }, 500);
    }
  },
};

// ===================== 1. 더미 결제 서버 =====================
async function pay(body, env) {
  const { uid, why } = await uidFromToken(body.idToken, env);
  if (!uid) return json({ error: "로그인 토큰이 유효하지 않음 (" + why + ")" }, 401);

  const product = PRODUCTS[body.product];
  if (!product) return json({ error: "없는 상품" }, 400);
  if (body.test === "fail") return json({ error: "결제 실패 (카드 거절 테스트)" }, 402);

  if (product.type === "nonconsumable" && await owns(uid, body.product, env))
    return json({ error: "이미 보유", alreadyOwned: true }, 409);

  // 거래 번호 + 서명된 영수증 발급
  const tx = "T" + Date.now() + Math.floor(Math.random() * 1e6);
  const payload = { tx, uid, product: body.product, price: product.price, time: Date.now() };
  const payloadB64 = b64url(new TextEncoder().encode(JSON.stringify(payload)));
  const receipt = payloadB64 + "." + await hmac(payloadB64, env.PAY_SECRET);

  // 결제 승인 기록 (status: paid). 지급 전에 게임이 꺼져도 다음 실행 때 이 기록으로 다시 지급 (2.3 지급 누락)
  await db(env, "PUT", `purchases/${uid}/${tx}`, {
    product: body.product, price: product.price, status: "paid", receipt, time: { ".sv": "timestamp" },
  });
  return json({ tx, receipt });
}

// ===================== 2. 우리 서버 : 영수증 검증 + 지급 =====================
async function verify(body, env) {
  const { uid, why } = await uidFromToken(body.idToken, env);
  if (!uid) return json({ error: "로그인 토큰이 유효하지 않음 (" + why + ")" }, 401);

  // ① 서명 확인 : 결제 서버의 키로 서명한 영수증인가
  const [payloadB64, sig] = String(body.receipt || "").split(".");
  if (!payloadB64 || !sig || sig !== await hmac(payloadB64, env.PAY_SECRET))
    return json({ error: "영수증 위조 (서명 불일치)" }, 400);

  const p = JSON.parse(new TextDecoder().decode(unb64url(payloadB64)));
  // ② 내 영수증인가 (남의 영수증을 가져와 쓰는 것 방지)
  if (p.uid !== uid) return json({ error: "다른 사용자의 영수증" }, 403);
  const product = PRODUCTS[p.product];
  if (!product) return json({ error: "없는 상품" }, 400);

  // ③ 결제 서버가 승인한 거래인가, 이미 지급한 거래인가 (2.5 중복 지급)
  const record = await db(env, "GET", `purchases/${uid}/${p.tx}`);
  if (!record || record.receipt !== body.receipt) return json({ error: "승인 기록이 없는 거래" }, 400);
  if (record.status === "granted") return json({ ok: true, already: true, product: p.product });

  // ④ 지급 (서버가 직접 씀) → ⑤ 지급 완료 기록 (2.6 구매 확인)
  if (product.coins > 0) {
    const coins = await db(env, "GET", `coins/${uid}`);
    if (coins) await db(env, "PATCH", `coins/${uid}`, { value: (coins.value || 0) + product.coins });
    else await db(env, "PUT", `coins/${uid}`, { value: product.coins, games: 0, updatedAt: { ".sv": "timestamp" } });
  }
  await db(env, "PATCH", `purchases/${uid}/${p.tx}`, { status: "granted", grantedAt: { ".sv": "timestamp" } });
  return json({ ok: true, product: p.product, coins: product.coins });
}

// ===================== 설정 점검 =====================
// 비밀 값은 내용을 보여 주지 않고 "있는지 / 형식이 맞는지"만 알려 줌
async function health(env) {
  const raw = env.FIREBASE_API_KEY || "";
  const key = apiKey(env);
  const out = {
    FIREBASE_API_KEY: !raw ? "없음" : {
      length: key.length, start: key.slice(0, 4), end: key.slice(-3),
      removedChars: raw.length - key.length,                 // 따옴표·공백 등 자동으로 지운 글자 수
      looksValid: /^AIza[0-9A-Za-z_-]{35}$/.test(key),
    },
    FIREBASE_DB_URL: !env.FIREBASE_DB_URL ? "없음" : env.FIREBASE_DB_URL.trim(),
    PAY_SECRET: env.PAY_SECRET ? "있음" : "없음",
    SERVICE_ACCOUNT: "없음",
  };
  if (env.SERVICE_ACCOUNT) {
    try { out.SERVICE_ACCOUNT = "있음 : " + JSON.parse(env.SERVICE_ACCOUNT).client_email; }
    catch { out.SERVICE_ACCOUNT = "있지만 JSON 형식이 아님 (파일 내용 전체를 붙여 넣었는지 확인)"; }
  }
  if (key) {   // 키가 Firebase 에서 실제로 통하는지
    const r = await fetch(`https://identitytoolkit.googleapis.com/v1/accounts:lookup?key=${key}`, {
      method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ idToken: "test" }),
    });
    const d = await r.json().catch(() => ({}));
    const msg = (d.error && d.error.message) || "";
    out.apiKeyCheck = msg.includes("INVALID_ID_TOKEN") ? "통과 (키 정상)" : "실패 : " + msg;
  }
  return json(out);
}

// 따옴표, 공백, 줄바꿈, 눈에 안 보이는 문자 등 API 키에 쓸 수 없는 글자를 지움
function apiKey(env) {
  return String(env.FIREBASE_API_KEY || "").replace(/[^0-9A-Za-z_-]/g, "");
}

// ===================== 공통 =====================
async function owns(uid, productId, env) {
  const all = await db(env, "GET", `purchases/${uid}`) || {};
  return Object.values(all).some(r => r.product === productId && r.status === "granted");
}

// 로그인 토큰 → uid (Firebase 가 직접 확인해 줌. 위조 토큰이면 실패)
// 실패하면 why 에 Firebase 가 알려 준 이유를 담음 (설정 문제를 찾기 쉽게)
async function uidFromToken(idToken, env) {
  if (!idToken) return { why: "토큰 없음 (로그인 안 됨)" };
  if (!apiKey(env)) return { why: "서버에 FIREBASE_API_KEY 시크릿이 없음" };
  const r = await fetch(`https://identitytoolkit.googleapis.com/v1/accounts:lookup?key=${apiKey(env)}`, {
    method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ idToken }),
  });
  const d = await r.json().catch(() => ({}));
  if (!r.ok) return { why: (d.error && d.error.message) || ("HTTP " + r.status) };
  return d.users && d.users[0] ? { uid: d.users[0].localId } : { why: "사용자를 찾을 수 없음" };
}

// Realtime Database REST (서비스 계정 권한 → 규칙과 상관없이 읽고 씀)
async function db(env, method, path, data) {
  const token = await accessToken(env);
  const r = await fetch(`${env.FIREBASE_DB_URL.trim().replace(/\/$/, "")}/${path}.json?access_token=${token}`, {
    method, headers: { "Content-Type": "application/json" }, body: data === undefined ? undefined : JSON.stringify(data),
  });
  if (!r.ok) throw new Error(`DB ${method} ${path} ${r.status} ${await r.text()}`);
  return r.json();
}

// 서비스 계정 키로 Google 액세스 토큰 발급 (1시간 유효, 재사용)
let cached = { token: "", exp: 0 };
async function accessToken(env) {
  const now = Math.floor(Date.now() / 1000);
  if (cached.token && cached.exp - 60 > now) return cached.token;

  const sa = JSON.parse(env.SERVICE_ACCOUNT);
  const enc = s => b64url(new TextEncoder().encode(JSON.stringify(s)));
  const unsigned = enc({ alg: "RS256", typ: "JWT" }) + "." + enc({
    iss: sa.client_email, aud: "https://oauth2.googleapis.com/token", iat: now, exp: now + 3600,
    scope: "https://www.googleapis.com/auth/firebase.database https://www.googleapis.com/auth/userinfo.email",
  });
  const pem = sa.private_key.replace(/-----[^-]+-----/g, "").replace(/\s/g, "");
  const key = await crypto.subtle.importKey("pkcs8", unb64(pem), { name: "RSASSA-PKCS1-v1_5", hash: "SHA-256" }, false, ["sign"]);
  const sig = await crypto.subtle.sign("RSASSA-PKCS1-v1_5", key, new TextEncoder().encode(unsigned));

  const r = await fetch("https://oauth2.googleapis.com/token", {
    method: "POST", headers: { "Content-Type": "application/x-www-form-urlencoded" },
    body: "grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Ajwt-bearer&assertion=" + unsigned + "." + b64url(new Uint8Array(sig)),
  });
  const d = await r.json();
  if (!d.access_token) throw new Error("서비스 계정 토큰 발급 실패 : " + JSON.stringify(d));
  cached = { token: d.access_token, exp: now + (d.expires_in || 3600) };
  return cached.token;
}

async function hmac(text, secret) {
  const key = await crypto.subtle.importKey("raw", new TextEncoder().encode(secret), { name: "HMAC", hash: "SHA-256" }, false, ["sign"]);
  return b64url(new Uint8Array(await crypto.subtle.sign("HMAC", key, new TextEncoder().encode(text))));
}

function b64url(bytes) {
  let s = ""; bytes.forEach(b => s += String.fromCharCode(b));
  return btoa(s).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
}
function unb64url(s) { return unb64(s.replace(/-/g, "+").replace(/_/g, "/")); }
function unb64(s) {
  s += "===".slice((s.length + 3) % 4);
  return Uint8Array.from(atob(s), c => c.charCodeAt(0));
}

function json(obj, status = 200) {
  return new Response(JSON.stringify(obj), {
    status,
    headers: { "Content-Type": "application/json; charset=utf-8", "Access-Control-Allow-Origin": "*", "Access-Control-Allow-Headers": "Content-Type" },
  });
}
