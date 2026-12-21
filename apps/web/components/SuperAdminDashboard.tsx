"use client";

import { useCallback, useEffect, useState } from "react";
import Link from "next/link";
import type { FormEvent } from "react";

type Overview = {
  totalUsers: number;
  institutions: number;
  teachers: number;
  institutionStudents: number;
  onlineLearners: number;
  publishedCourses: number;
  activeOnlineEnrollments: number;
};
type Institution = {
  id: string; name: string; slug: string; createdAtUtc: string;
  memberCount: number; teacherCount: number; studentCount: number;
  courseCount: number; publishedCourseCount: number;
};
type Teacher = {
  id: string; tenantId: string; institution: string; userId: string;
  email: string; displayName: string; joinedAtUtc: string; assignedCourses: number;
};
type Learner = {
  id: string; email: string; displayName: string; createdAtUtc: string; enrolledCourses: number;
};
type Tab = "overview" | "teachers" | "learners" | "institutions" | "reports";

const API = (process.env.NEXT_PUBLIC_PLATFORM_API_URL ?? "http://localhost:8080").replace(/\/$/, "");

class ApiError extends Error {
  constructor(message: string, public status: number) { super(message); }
}

async function request<T>(path: string, options: RequestInit = {}): Promise<T> {
  const headers = new Headers(options.headers);
  const method = (options.method ?? "GET").toUpperCase();
  if (!["GET", "HEAD"].includes(method)) {
    const tokenResponse = await fetch(API + "/api/v1/auth/csrf", { credentials: "include", cache: "no-store" });
    const tokenData = await tokenResponse.json().catch(() => null);
    if (!tokenResponse.ok) throw new ApiError("Could not obtain the security token.", tokenResponse.status);
    headers.set("X-CSRF-TOKEN", tokenData.requestToken);
  }
  if (options.body) headers.set("Content-Type", "application/json");
  const response = await fetch(API + path, { ...options, method, headers, credentials: "include", cache: "no-store" });
  const data = response.status === 204 ? null : await response.json().catch(() => null);
  if (!response.ok) {
    const validation = data?.errors ? Object.values(data.errors).flat().join(" ") : "";
    throw new ApiError(data?.error || data?.detail || validation || data?.title || `Request failed (${response.status}).`, response.status);
  }
  return data as T;
}

const tabs: { id: Tab; label: string }[] = [
  { id: "overview", label: "Overview" },
  { id: "teachers", label: "Teachers" },
  { id: "learners", label: "Online learners" },
  { id: "institutions", label: "Institutions" },
  { id: "reports", label: "Reports" }
];

export default function SuperAdminDashboard() {
  const [authenticated, setAuthenticated] = useState(false);
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [tab, setTab] = useState<Tab>("overview");
  const [overview, setOverview] = useState<Overview | null>(null);
  const [institutions, setInstitutions] = useState<Institution[]>([]);
  const [teachers, setTeachers] = useState<Teacher[]>([]);
  const [learners, setLearners] = useState<Learner[]>([]);
  const [teacherEmail, setTeacherEmail] = useState("");
  const [teacherTenantId, setTeacherTenantId] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");

  const refresh = useCallback(async () => {
    const [summary, institutionRows, teacherRows, learnerRows] = await Promise.all([
      request<Overview>("/api/v1/platform/overview"),
      request<Institution[]>("/api/v1/platform/institutions"),
      request<Teacher[]>("/api/v1/platform/teachers"),
      request<Learner[]>("/api/v1/platform/online-learners")
    ]);
    setOverview(summary);
    setInstitutions(institutionRows);
    setTeachers(teacherRows);
    setLearners(learnerRows);
    setTeacherTenantId(current => current || institutionRows[0]?.id || "");
  }, []);

  useEffect(() => {
    let active = true;
    void Promise.resolve().then(async () => {
      try {
        await refresh();
        if (active) setAuthenticated(true);
      } catch (e) {
        if (!active) return;
        if (e instanceof ApiError && e.status === 403)
          setError("This account does not have Super Admin access. Sign in with an authorized platform administrator account.");
      }
    });
    return () => { active = false; };
  }, [refresh]);

  async function signIn(event: FormEvent) {
    event.preventDefault();
    setBusy(true); setError(""); setNotice("");
    try {
      await request("/api/v1/auth/login", {
        method: "POST",
        body: JSON.stringify({ email, password, rememberMe: true })
      });
      await refresh();
      setAuthenticated(true);
      setPassword("");
    } catch (e) {
      setError(e instanceof Error ? e.message : "Could not sign in.");
    } finally { setBusy(false); }
  }

  async function addTeacher(event: FormEvent) {
    event.preventDefault();
    setBusy(true); setError(""); setNotice("");
    try {
      await request("/api/v1/platform/teachers", {
        method: "POST",
        body: JSON.stringify({ tenantId: teacherTenantId, email: teacherEmail })
      });
      setTeacherEmail("");
      await refresh();
      setNotice("Teacher added to the selected institution.");
    } catch (e) { setError(e instanceof Error ? e.message : "Could not add teacher."); }
    finally { setBusy(false); }
  }

  async function removeTeacher(teacher: Teacher) {
    if (!window.confirm(`Remove ${teacher.email} from ${teacher.institution}? Their account will remain active.`)) return;
    setBusy(true); setError(""); setNotice("");
    try {
      await request(`/api/v1/platform/teachers/${teacher.tenantId}/${teacher.userId}`, { method: "DELETE" });
      await refresh();
      setNotice(`${teacher.email} was removed from ${teacher.institution}.`);
    } catch (e) { setError(e instanceof Error ? e.message : "Could not remove teacher."); }
    finally { setBusy(false); }
  }

  async function signOut() {
    setBusy(true);
    try { await request("/api/v1/auth/logout", { method: "POST" }); }
    finally { setAuthenticated(false); setOverview(null); setPassword(""); setBusy(false); setNotice(""); setError(""); }
  }

  const cards = overview ? [
    ["Total accounts", overview.totalUsers],
    ["Institutions", overview.institutions],
    ["Teachers", overview.teachers],
    ["Online learners", overview.onlineLearners],
    ["Institution students", overview.institutionStudents],
    ["Published courses", overview.publishedCourses],
    ["Active online enrolments", overview.activeOnlineEnrollments]
  ] as [string, number][] : [];

  if (!authenticated) return <main className="superadmin-shell">
    <header className="superadmin-header"><Link href="/" className="superadmin-brand">VT</Link><div><p className="eyebrow">VIRTUAL TEACHER · PLATFORM CONTROL</p><h1>Super Admin</h1></div></header>
    <section className="superadmin-login">
      <p className="eyebrow">RESTRICTED PLATFORM ACCESS</p>
      <h2>Sign in to platform management</h2>
      <p>Manage all institutions, teachers and online learners from one central workspace.</p>
      <form onSubmit={signIn}>
        <label>Email address<input type="email" value={email} onChange={e => setEmail(e.target.value)} required autoComplete="username" /></label>
        <label>Password<input type="password" value={password} onChange={e => setPassword(e.target.value)} required autoComplete="current-password" /></label>
        <button disabled={busy}>{busy ? "Signing in…" : "Sign in as Super Admin"}</button>
      </form>
      {error && <p className="superadmin-error" role="alert">{error}</p>}
      <p className="superadmin-hint">Super Admin access is granted by the platform owner. It cannot be selected during public registration.</p>
    </section>
  </main>;

  return <main className="superadmin-shell">
    <header className="superadmin-header">
      <Link href="/" className="superadmin-brand">VT</Link>
      <div><p className="eyebrow">VIRTUAL TEACHER · PLATFORM CONTROL</p><h1>Super Admin</h1></div>
      <button className="superadmin-signout" onClick={() => void signOut()} disabled={busy}>Sign out</button>
    </header>
    <div className="superadmin-layout">
      <aside className="superadmin-sidebar">
        <p className="eyebrow">MANAGEMENT</p>
        {tabs.map(item => <button key={item.id} className={tab === item.id ? "active" : ""} onClick={() => setTab(item.id)}>{item.label}</button>)}
      </aside>
      <section className="superadmin-main">
        <div className="superadmin-page-title">
          <div><p className="eyebrow">PLATFORM OVERVIEW</p><h2>{tabs.find(item => item.id === tab)?.label}</h2></div>
          <button className="superadmin-refresh" disabled={busy} onClick={() => { setBusy(true); void refresh().catch(e => setError(e.message)).finally(() => setBusy(false)); }}>Refresh data</button>
        </div>
        {tab === "overview" && <>
          <div className="superadmin-metrics">{cards.map(([label, value]) => <article key={label}><span>{label}</span><strong>{value.toLocaleString()}</strong></article>)}</div>
          <article className="superadmin-panel"><h3>Platform activity</h3><p>Published courses are available in the public catalogue. Online learners are accounts that are not linked to an institution.</p><div className="superadmin-quicklinks"><button onClick={() => setTab("teachers")}>Manage teachers</button><button onClick={() => setTab("learners")}>View online learners</button><button onClick={() => setTab("institutions")}>View institutions</button></div></article>
        </>}
        {tab === "teachers" && <>
          <article className="superadmin-panel">
            <h3>Add a teacher</h3><p>Enter an existing account email and choose the institution. If the teacher has not registered yet, ask them to create an account first.</p>
            <form className="superadmin-add-form" onSubmit={addTeacher}>
              <label>Teacher account email<input type="email" value={teacherEmail} onChange={e => setTeacherEmail(e.target.value)} placeholder="teacher@example.com" required /></label>
              <label>Institution<select value={teacherTenantId} onChange={e => setTeacherTenantId(e.target.value)} required><option value="">Choose institution</option>{institutions.map(item => <option key={item.id} value={item.id}>{item.name}</option>)}</select></label>
              <button disabled={busy || !teacherTenantId}>{busy ? "Please wait…" : "Add teacher"}</button>
            </form>
          </article>
          <article className="superadmin-panel"><div className="superadmin-panel-heading"><h3>Teachers ({teachers.length})</h3><span>Across all institutions</span></div>
            {teachers.length ? <div className="superadmin-table-wrap"><table className="superadmin-table"><thead><tr><th>Teacher</th><th>Institution</th><th>Assigned courses</th><th>Action</th></tr></thead><tbody>{teachers.map(item => <tr key={item.id}><td><strong>{item.displayName || "Teacher"}</strong><small>{item.email}</small></td><td>{item.institution}</td><td>{item.assignedCourses}</td><td><button className="superadmin-danger" disabled={busy} onClick={() => void removeTeacher(item)}>Remove</button></td></tr>)}</tbody></table></div> : <p className="superadmin-empty">No teachers have been added yet.</p>}
          </article>
        </>}
        {tab === "learners" && <article className="superadmin-panel"><div className="superadmin-panel-heading"><h3>Online learners ({learners.length})</h3><span>Accounts not linked to an institution</span></div>
          {learners.length ? <div className="superadmin-table-wrap"><table className="superadmin-table"><thead><tr><th>Learner</th><th>Registered</th><th>Enrolled courses</th></tr></thead><tbody>{learners.map(item => <tr key={item.id}><td><strong>{item.displayName || "Learner"}</strong><small>{item.email}</small></td><td>{new Date(item.createdAtUtc).toLocaleDateString()}</td><td>{item.enrolledCourses}</td></tr>)}</tbody></table></div> : <p className="superadmin-empty">No online learners found.</p>}
        </article>}
        {tab === "institutions" && <article className="superadmin-panel"><div className="superadmin-panel-heading"><h3>Institutions ({institutions.length})</h3><span>Platform-wide directory</span></div>
          <div className="superadmin-table-wrap"><table className="superadmin-table"><thead><tr><th>Institution</th><th>Members</th><th>Teachers</th><th>Students</th><th>Courses</th></tr></thead><tbody>{institutions.map(item => <tr key={item.id}><td><strong>{item.name}</strong><small>/{item.slug}</small></td><td>{item.memberCount}</td><td>{item.teacherCount}</td><td>{item.studentCount}</td><td>{item.courseCount} <small>({item.publishedCourseCount} published)</small></td></tr>)}</tbody></table></div>
        </article>}
        {tab === "reports" && <>
          <div className="superadmin-metrics">{cards.map(([label, value]) => <article key={label}><span>{label}</span><strong>{value.toLocaleString()}</strong></article>)}</div>
          <article className="superadmin-panel"><h3>Institution performance summary</h3><div className="superadmin-table-wrap"><table className="superadmin-table"><thead><tr><th>Institution</th><th>Members</th><th>Teachers</th><th>Students</th><th>Published courses</th></tr></thead><tbody>{institutions.map(item => <tr key={item.id}><td>{item.name}</td><td>{item.memberCount}</td><td>{item.teacherCount}</td><td>{item.studentCount}</td><td>{item.publishedCourseCount}</td></tr>)}</tbody></table></div></article>
        </>}
        {notice && <p className="superadmin-notice" role="status">{notice}</p>}
        {error && <p className="superadmin-error" role="alert">{error}</p>}
      </section>
    </div>
    <footer className="superadmin-footer">Virtual Teacher · Platform administration</footer>
  </main>;
}
