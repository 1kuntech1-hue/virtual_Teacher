"use client";

import { FormEvent, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";

const API = (process.env.NEXT_PUBLIC_PLATFORM_API_URL ?? "http://localhost:8080").replace(/\/$/, "");
type AuthResult = { role?: string; memberships?: { tenantId: string; tenantName: string; role: string }[] };

async function csrf(): Promise<string> {
  const response = await fetch(API + "/api/v1/auth/csrf", { credentials: "include", cache: "no-store" });
  const data = await response.json().catch(() => null);
  if (!response.ok || !data?.requestToken) throw new Error("Could not start a secure session. Check that the API is running.");
  return data.requestToken as string;
}

async function post<T>(path: string, body: unknown): Promise<T> {
  const token = await csrf();
  const response = await fetch(API + path, {
    method: "POST", credentials: "include", cache: "no-store",
    headers: { "Content-Type": "application/json", "X-CSRF-TOKEN": token },
    body: JSON.stringify(body)
  });
  const data = await response.json().catch(() => null);
  if (!response.ok) {
    const validation = data?.errors
      ? Object.entries(data.errors).flatMap(([field, messages]) =>
          (Array.isArray(messages) ? messages : [String(messages)]).map(message => `${field}: ${message}`)
        ).join(" ")
      : "";
    throw new Error(data?.error ?? validation ?? data?.detail ?? data?.title ?? `Request failed (${response.status}).`);
  }
  return data as T;
}

export default function TeacherAccess() {
  const router = useRouter();
  const [mode, setMode] = useState<"signin" | "signup">("signin");
  const [name, setName] = useState("");
  const [email, setEmail] = useState("");
  const [phoneNumber, setPhoneNumber] = useState("");
  const [password, setPassword] = useState("");
  const [confirm, setConfirm] = useState("");
  const [showPassword, setShowPassword] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");

  async function submit(event: FormEvent) {
    event.preventDefault();
    setBusy(true); setError(""); setNotice("");
    try {
      if (mode === "signup") {
        if (password !== confirm) throw new Error("Passwords do not match.");
        await post<AuthResult>("/api/v1/auth/register", { email: email.trim(), password, displayName: name.trim(), phoneNumber: phoneNumber.trim(), requestTeacherAccess: true });
        setMode("signin");
        setNotice("Your registration and mobile number have been submitted. Super Admin will call to verify your details and approve Teacher access. You can sign in after approval.");
        setPassword(""); setConfirm("");
        return;
      }
      const result = await post<AuthResult>("/api/v1/auth/login", { email: email.trim(), password, rememberMe: true });
      if (result.role !== "Teacher") {
        const memberships = result.memberships ?? [];
        const pending = memberships.length === 0
          ? "Your account is not yet linked to an institution."
          : "Your current institution role is " + result.role + ".";
        setError(pending + " Ask the institution Owner or Admin to add or change your membership to Teacher, then sign in again.");
        await post("/api/v1/auth/logout", {});
        return;
      }
      router.replace("/teacher");
      router.refresh();
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Unable to continue.");
    } finally {
      setBusy(false);
    }
  }

  return (
    <main className="auth-experience">
      <header className="auth-site-header">
        <Link href="/" className="auth-site-brand"><span className="auth-brand-mark">VT</span><span><strong>Virtual Teacher</strong><small>Educator access</small></span></Link>
        <nav aria-label="Main navigation"><Link href="/courses">Courses</Link><Link href="/features">Features</Link><Link href="/">Main sign in</Link></nav>
      </header>
      <aside className="auth-visual">
        <div className="auth-visual-top"><span className="auth-brand-mark">VT</span><span className="auth-brand-name">VIRTUAL TEACHER</span><span className="auth-live"><i/> EDUCATOR STUDIO</span></div>
        <div className="teacher-stage" aria-hidden="true">
          <div className="teacher-glow"/>
          <img className="teacher-portrait" src="/images/virtual-teacher-login-background.png" alt="Virtual Teacher educator workspace"/>
          <div className="teacher-caption"><span className="teacher-caption-kicker">YOUR TEACHING STUDIO</span><strong>Create. Teach.<br/>Inspire learners.</strong><span>Prepare courses, manage lessons and guide students.</span></div>
        </div>
        <div className="auth-visual-footer"><span>Teacher-led. AI-supported.</span><span>EDUCATOR ACCESS</span></div>
      </aside>
      <section className="auth-form-side"><div className="auth-form-wrap">
        <div className="auth-mobile-brand"><span className="auth-brand-mark">VT</span><span>TEACHER ACCESS</span></div>
        <p className="eyebrow">{mode === "signin" ? "TEACHER WORKSPACE" : "CREATE YOUR ACCOUNT"}</p>
        <h2>{mode === "signin" ? "Welcome, educator." : "Register your account."}</h2>
        <p className="auth-subtitle">{mode === "signin" ? "Sign in with an institution-approved Teacher account." : "Create your login first. Your institution Owner or Admin must approve Teacher access."}</p>
        <div className="auth-tabs" role="tablist" aria-label="Teacher authentication">
          <button type="button" role="tab" aria-selected={mode === "signin"} className={mode === "signin" ? "selected" : ""} onClick={() => { setMode("signin"); setError(""); setNotice(""); }}>Teacher sign in</button>
          <button type="button" role="tab" aria-selected={mode === "signup"} className={mode === "signup" ? "selected" : ""} onClick={() => { setMode("signup"); setError(""); setNotice(""); }}>Register</button>
        </div>
        <form className="auth-fields" onSubmit={submit}>
          {mode === "signup" && <label>Full name<input value={name} onChange={event => setName(event.target.value)} required minLength={2} maxLength={120} autoComplete="name" placeholder="Your full name"/></label>}
          {mode === "signup" && <label>Mobile number<input type="tel" value={phoneNumber} onChange={event => setPhoneNumber(event.target.value)} required minLength={7} maxLength={32} autoComplete="tel" placeholder="Enter your mobile number"/></label>}
          <label>Email address<input type="email" value={email} onChange={event => setEmail(event.target.value)} required maxLength={256} autoComplete="email" placeholder="you@example.com"/></label>
          <label>Password<div className="password-control"><input type={showPassword ? "text" : "password"} value={password} onChange={event => setPassword(event.target.value)} required minLength={mode === "signup" ? 10 : 1} maxLength={128} autoComplete={mode === "signup" ? "new-password" : "current-password"} placeholder={mode === "signup" ? "10+ characters, mixed case, number & symbol" : "Enter your password"}/><button type="button" onClick={() => setShowPassword(value => !value)}>{showPassword ? "Hide" : "Show"}</button></div></label>
          {mode === "signup" && <label>Confirm password<div className="password-control"><input type={showPassword ? "text" : "password"} value={confirm} onChange={event => setConfirm(event.target.value)} required minLength={10} maxLength={128} autoComplete="new-password" placeholder="Re-enter your password"/></div></label>}
          {mode === "signup" && <p className="auth-signup-note">Super Admin will contact you on this mobile number, verify your identity and approve your Teacher access. Registration alone does not grant Teacher privileges.</p>}
          <button type="submit" className="auth-primary" disabled={busy} aria-busy={busy}>{busy ? "Please wait…" : mode === "signin" ? "Sign in to Teacher Workspace" : "Create account"} <span>→</span></button>
        </form>
        {error && <p className="auth-feedback error" role="alert">{error}</p>}
        {notice && <p className="auth-feedback success" role="status">{notice}</p>}
        <p className="auth-terms">Teacher access is controlled by institution membership. A registration form cannot grant itself privileged access.</p>
      </div></section>
    </main>
  );
}
