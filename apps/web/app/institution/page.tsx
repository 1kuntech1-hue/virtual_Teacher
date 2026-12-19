"use client";

import { useCallback, useState } from "react";
import Link from "next/link";
import type { FormEvent } from "react";

type Tenant = { id: string; name: string; slug: string; role: string };
type Member = { userId: string; email: string; displayName: string; role: string; joinedAtUtc: string };

const API = (process.env.NEXT_PUBLIC_PLATFORM_API_URL ?? "http://localhost:8080").replace(/\/$/, "");
const ROLES = ["Admin", "Teacher", "Student", "Reviewer"];

async function csrfToken() {
  const response = await fetch(`${API}/api/v1/auth/csrf`, { credentials: "include", cache: "no-store" });
  const data = await response.json();
  if (!response.ok) throw new Error(data.error ?? "Could not obtain security token.");
  return data.requestToken as string;
}

async function api<T>(path: string, options: RequestInit = {}, tenantId?: string): Promise<T> {
  const headers = new Headers(options.headers);
  if (tenantId) headers.set("X-Tenant-Id", tenantId);
  if (options.method && !["GET", "HEAD"].includes(options.method.toUpperCase())) {
    headers.set("X-CSRF-TOKEN", await csrfToken());
  }
  if (options.body) headers.set("Content-Type", "application/json");
  const response = await fetch(`${API}${path}`, { ...options, headers, credentials: "include", cache: "no-store" });
  const payload = response.status === 204 ? null : await response.json().catch(() => null);
  if (!response.ok) { const validation = payload?.errors ? Object.values(payload.errors).flat().join(" ") : ""; throw new Error(payload?.error ?? payload?.detail ?? validation ?? payload?.title ?? `Request failed (${response.status}).`); }
  return payload as T;
}

export default function InstitutionMembersPage() {
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [loggedIn, setLoggedIn] = useState(false);
  const [tenants, setTenants] = useState<Tenant[]>([]);
  const [tenantId, setTenantId] = useState("");
  const [members, setMembers] = useState<Member[]>([]);
  const [currentRole, setCurrentRole] = useState("");
  const [newEmail, setNewEmail] = useState("");
  const [newName, setNewName] = useState("");
  const [newPassword, setNewPassword] = useState("");
  const [showNewPassword, setShowNewPassword] = useState(false);
  const [showPassword, setShowPassword] = useState(false);
  const [newRole, setNewRole] = useState("Student");
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState("");
  const [error, setError] = useState("");

  const selectedTenant = tenants.find(t => t.id === tenantId);
  const canManage = currentRole === "Owner" || currentRole === "Admin";
  const assignableRoles = currentRole === "Owner" ? ROLES : ["Teacher", "Student", "Reviewer"];

  const loadMembers = useCallback(async (id: string) => {
    const [list, context] = await Promise.all([
      api<Member[]>("/api/v1/tenant/members", {}, id),
      api<{ tenantId: string; role: string }>("/api/v1/tenant/context", {}, id)
    ]);
    setMembers(list);
    setCurrentRole(context.role);
  }, []);

  async function signIn(event: FormEvent) {
    event.preventDefault(); setBusy(true); setError(""); setNotice("");
    try {
      await api("/api/v1/auth/login", { method: "POST", body: JSON.stringify({ email, password, rememberMe: false }) });
      const list = await api<Tenant[]>("/api/v1/tenants");
      setTenants(list); setLoggedIn(true);
      if (list.length) {
        setTenantId(list[0].id);
        await loadMembers(list[0].id);
      }
      setNotice("Signed in successfully.");
    } catch (e) { setError(e instanceof Error ? e.message : "Login failed."); }
    finally { setBusy(false); }
  }

  async function selectTenant(id: string) {
    setTenantId(id);
    if (!id) return;
    setBusy(true); setError("");
    try { await loadMembers(id); }
    catch (e) { setError(e instanceof Error ? e.message : "Could not load members."); }
    finally { setBusy(false); }
  }

  async function addMember(event: FormEvent) {
    event.preventDefault(); if (!tenantId) return;
    setBusy(true); setError(""); setNotice("");
    try {
      await api("/api/v1/tenant/members", { method: "POST", body: JSON.stringify({ email: newEmail, role: newRole }) }, tenantId);
      setNewEmail(""); await loadMembers(tenantId); setNotice("Member added successfully.");
    } catch (e) { setError(e instanceof Error ? e.message : "Could not add member."); }
    finally { setBusy(false); }
  }

  async function createMemberAccount(event: FormEvent) {
    event.preventDefault(); if (!tenantId) return;
    setBusy(true); setError(""); setNotice("");
    try {
      await api("/api/v1/tenant/members/accounts", {
        method: "POST",
        body: JSON.stringify({ email: newEmail, displayName: newName, password: newPassword, role: newRole })
      }, tenantId);
      setNewEmail(""); setNewName(""); setNewPassword("");
      await loadMembers(tenantId);
      setNotice("New account created and added to this institution.");
    } catch (e) { setError(e instanceof Error ? e.message : "Could not create account."); }
    finally { setBusy(false); }
  }

  async function changeRole(member: Member, role: string) {
    if (!tenantId || role === member.role) return;
    setBusy(true); setError(""); setNotice("");
    try {
      await api(`/api/v1/tenant/members/${member.userId}/role`, { method: "PUT", body: JSON.stringify({ role }) }, tenantId);
      await loadMembers(tenantId); setNotice(`Updated ${member.email} to ${role}.`);
    } catch (e) { setError(e instanceof Error ? e.message : "Could not update role."); }
    finally { setBusy(false); }
  }

  async function signOut() {
    setBusy(true);
    try { await api("/api/v1/auth/logout", { method: "POST" }); }
    finally { setLoggedIn(false); setTenants([]); setMembers([]); setTenantId(""); setCurrentRole(""); setBusy(false); }
  }

  return <main className="institution-shell">
    <header className="institution-topbar">
      <Link className="institution-brand" href="/">VT</Link>
      <div><p className="eyebrow">VIRTUAL TEACHER · PLATFORM</p><h1>Institution workspace</h1></div>
      <Link className="back-link" href="/">Back to teacher chat</Link>
    </header>

    {!loggedIn ? <section className="panel login-panel">
      <p className="eyebrow">SECURE ACCESS</p><h2>Sign in to your institution</h2>
      <p className="panel-muted">Use one of the test accounts you registered through the API.</p>
      <form className="member-form login-form" onSubmit={signIn}>
        <label>Email<input type="email" value={email} onChange={e => setEmail(e.target.value)} required autoComplete="username" /></label>
        <label>Password<div className="password-control"><input type={showPassword ? "text" : "password"} value={password} onChange={e => setPassword(e.target.value)} required autoComplete="current-password" /><button type="button" aria-label={showPassword ? "Hide password" : "Show password"} aria-pressed={showPassword} onClick={() => setShowPassword(v => !v)}>{showPassword ? "Hide" : "Show"}</button></div></label>
        <button disabled={busy}>{busy ? "Signing in…" : "Sign in"}</button>
      </form>
    </section> : <>
      <section className="workspace-intro">
        <div><p className="eyebrow">ACCESS CONTROL</p><h2>Members & roles</h2><p className="panel-muted">Manage who can access this institution and what they can do.</p></div>
        <button className="secondary-button" onClick={signOut} disabled={busy}>Sign out</button>
      </section>
      <section className="panel tenant-panel">
        <label>Active institution
          <select value={tenantId} onChange={e => void selectTenant(e.target.value)}>
            {tenants.map(t => <option key={t.id} value={t.id}>{t.name}</option>)}
          </select>
        </label>
        {selectedTenant && <div className="role-summary"><span className="role-chip">{currentRole || selectedTenant.role}</span><span className="panel-muted">Your role in this institution</span></div>}
      </section>
      {canManage && <section className="panel">
        <div className="section-heading"><div><p className="eyebrow">INVITE EXISTING ACCOUNT</p><h3>Add a member</h3></div></div>
        <form className="member-form add-member-form" onSubmit={addMember}>
          <label>Registered user&apos;s email<input type="email" value={newEmail} onChange={e => setNewEmail(e.target.value)} placeholder="person@example.com" required /></label>
          <label>Institution role<select value={newRole} onChange={e => setNewRole(e.target.value)}>{assignableRoles.map(r => <option key={r}>{r}</option>)}</select></label>
          <button disabled={busy}>{busy ? "Please wait…" : "Add member"}</button>
        </form>
        <p className="panel-muted small-note">The user must already have an account. Owner can assign Admin, Teacher, Student or Reviewer. Admin can assign Teacher, Student or Reviewer.</p>
      </section>}
      {canManage && <section className="panel">
        <div className="section-heading"><div><p className="eyebrow">CREATE ACCOUNT</p><h3>Create a new institution member</h3></div></div>
        <form className="member-form add-member-form" onSubmit={createMemberAccount}>
          <label>Full name<input value={newName} onChange={e => setNewName(e.target.value)} required minLength={2} maxLength={120} autoComplete="name" /></label>
          <label>Email address<input type="email" value={newEmail} onChange={e => setNewEmail(e.target.value)} required maxLength={256} autoComplete="email" /></label>
          <label>Initial password<div className="password-control"><input type={showNewPassword ? "text" : "password"} value={newPassword} onChange={e => setNewPassword(e.target.value)} required minLength={10} maxLength={128} autoComplete="new-password" /><button type="button" aria-label={showNewPassword ? "Hide initial password" : "Show initial password"} aria-pressed={showNewPassword} onClick={() => setShowNewPassword(v => !v)}>{showNewPassword ? "Hide" : "Show"}</button></div></label>
          <label>Institution role<select value={newRole} onChange={e => setNewRole(e.target.value)}>{assignableRoles.map(r => <option key={r}>{r}</option>)}</select></label>
          <button type="submit" disabled={busy}>{busy ? "Creating account…" : "Create account and add member"}</button>
        </form>
        <p className="panel-muted small-note">The account is created immediately with the selected institution role. Use a unique email address and a strong initial password.</p>
      </section>}
      <section className="panel members-panel">
        <div className="section-heading"><div><p className="eyebrow">INSTITUTION DIRECTORY</p><h3>People ({members.length})</h3></div><button className="secondary-button" onClick={() => tenantId && loadMembers(tenantId)} disabled={busy}>Refresh</button></div>
        {members.length ? <div className="members-table-wrap"><table className="members-table"><thead><tr><th>Member</th><th>Email</th><th>Role</th><th>Joined</th></tr></thead><tbody>
          {members.map(member => <tr key={member.userId}><td><strong>{member.displayName || "Unnamed user"}</strong></td><td>{member.email}</td><td>{canManage && member.role !== "Owner" && (currentRole === "Owner" || member.role !== "Admin") ? <select aria-label={`Role for ${member.email}`} value={member.role} disabled={busy} onChange={e => changeRole(member, e.target.value)}>{(currentRole === "Owner" ? ROLES : ["Teacher", "Student", "Reviewer"]).map(r => <option key={r}>{r}</option>)}</select> : <span className="role-chip">{member.role}</span>}</td><td>{new Date(member.joinedAtUtc).toLocaleDateString()}</td></tr>)}
        </tbody></table></div> : <p className="panel-muted empty-state">No members found for this institution.</p>}
        {!canManage && <p className="panel-muted small-note">Your {currentRole} role is read-only for member management.</p>}
      </section>
    </>}
    {notice && <p className="notice-banner" role="status">{notice}</p>}
    {error && <p className="error-banner" role="alert">{error}</p>}
    <footer className="institution-footer">Virtual Teacher · Phase 1 access-control workspace</footer>
  </main>;
}
