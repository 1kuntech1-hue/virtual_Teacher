import { NextRequest, NextResponse } from "next/server";
export const runtime = "nodejs";

export async function POST(request: NextRequest) {
  let body: unknown;
  try { body = await request.json(); }
  catch { return NextResponse.json({ detail: "Request body must be valid JSON." }, { status: 400 }); }
  if (!body || typeof body !== "object" || !("message" in body) || typeof body.message !== "string") {
    return NextResponse.json({ detail: "A message string is required." }, { status: 422 });
  }
  const message = body.message.trim();
  if (!message || message.length > 8000) {
    return NextResponse.json({ detail: "Message must contain 1–8000 characters." }, { status: 422 });
  }
  const baseUrl = process.env.AI_API_URL ?? "http://127.0.0.1:8000";
  try {
    const upstream = await fetch(`${baseUrl.replace(/\/$/, "")}/api/v1/chat`, {
      method: "POST", headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ message }), cache: "no-store",
      signal: AbortSignal.timeout(100_000)
    });
    return NextResponse.json(await upstream.json(), { status: upstream.status });
  } catch {
    return NextResponse.json({ detail: "AI API is unavailable. Start the Python AI service on port 8000." }, { status: 503 });
  }
}
