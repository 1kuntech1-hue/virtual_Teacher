"use client";
import { useState } from "react";
import Link from "next/link";
import type { FormEvent } from "react";
type Message = { role: "student" | "teacher"; content: string };

export default function HomePage() {
  const [messages, setMessages] = useState<Message[]>([
    { role: "teacher", content: "Hello! I am your virtual teacher. Ask a question to test the development environment." }
  ]);
  const [input, setInput] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function sendMessage(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const message = input.trim();
    if (!message || busy) return;
    setMessages(current => [...current, { role: "student", content: message }]);
    setInput(""); setBusy(true); setError(null);
    try {
      const response = await fetch("/api/chat", {
        method: "POST", headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ message })
      });
      const payload: { answer?: string; detail?: string } = await response.json();
      if (!response.ok) throw new Error(payload.detail ?? "AI service request failed.");
      setMessages(current => [...current, { role: "teacher", content: payload.answer ?? "No answer returned." }]);
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Unexpected request error.");
    } finally { setBusy(false); }
  }

  return <main className="shell">
    <header className="topbar"><div className="brand-mark">VT</div>
      <div><p className="eyebrow">LEARNING PLATFORM</p><h1>Virtual Teacher</h1></div>
      <nav className="phase-pill workspace-nav"><Link href="/owner">Owner</Link> · <Link href="/admin">Admin</Link> · <Link href="/teacher">Teacher</Link> · <Link href="/student">Student</Link></nav>
    </header>
    <section className="hero"><p className="eyebrow">YOUR PERSONAL LEARNING SPACE</p>
      <h2>Learn by asking.<br/><span>Understand by doing.</span></h2>
      <p className="hero-copy">This first connected slice verifies the web-to-AI-service path before the full teaching intelligence is added.</p>
    </section>
    <section className="chat-card" aria-label="Teacher chat">
      <div className="chat-heading"><div><span className="status-dot"/> <strong>AI Teacher</strong></div><span className="muted">Text session</span></div>
      <div className="messages" aria-live="polite">
        {messages.map((message, index) => <div className={`message-row ${message.role}`} key={`${message.role}-${index}`}>
          <div className="avatar" aria-hidden="true">{message.role === "teacher" ? "T" : "S"}</div>
          <div className="message-bubble"><span className="message-label">{message.role === "teacher" ? "TEACHER" : "YOU"}</span><p>{message.content}</p></div>
        </div>)}
        {busy && <p className="typing">Teacher is preparing a response…</p>}
      </div>
      {error && <p className="error" role="alert">{error}</p>}
      <form className="composer" onSubmit={sendMessage}>
        <label className="sr-only" htmlFor="question">Ask your teacher</label>
        <input id="question" value={input} onChange={event => setInput(event.target.value)} placeholder="Ask a question…" maxLength={8000}/>
        <button type="submit" disabled={busy || !input.trim()}>{busy ? "Sending…" : "Send"}</button>
      </form>
      <p className="disclaimer">Development demo · Do not enter personal or sensitive information.</p>
    </section>
    <footer>Virtual Teacher & Interviewer SaaS · Early development build</footer>
  </main>;
}
