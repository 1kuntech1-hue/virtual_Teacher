"use client";

import { useCallback, useEffect, useState } from "react";
import type { FormEvent } from "react";

type AvatarProfile = {
  id: string;
  displayName: string;
  teachingLanguage: string;
  status: string;
  consentVersion: string | null;
  consentGrantedAtUtc: string | null;
  consentRevokedAtUtc: string | null;
  consentActive: boolean;
};
type AvatarMedia = {
  id: string;
  originalFileName: string;
  mediaType: string;
  contentType: string;
  sizeBytes: number;
  status: string;
  uploadedAtUtc: string;
};
type AvatarJob = {
  id: string;
  mediaId: string | null;
  jobType: string;
  provider: string;
  status: string;
  message: string;
  createdAtUtc: string;
};
type AvatarState = {
  profile: AvatarProfile | null;
  media: AvatarMedia[];
  jobs: AvatarJob[];
  consentVersion: string;
};

const API = (process.env.NEXT_PUBLIC_PLATFORM_API_URL ?? "http://localhost:8080").replace(/\/$/, "");
const BASE = "/api/v1/teacher/avatar";
const CONSENT_COPY = "I confirm that I own this photo/video or have permission to use it. I explicitly consent to Virtual Teacher storing this media in private application storage and using it to create a synthetic teaching avatar and lesson videos after an avatar-generation provider is configured. I understand that I can revoke this consent and delete my uploaded media.";

async function securityToken(): Promise<string> {
  const response = await fetch(API + "/api/v1/auth/csrf", { credentials: "include", cache: "no-store" });
  const data = await response.json().catch(() => null);
  if (!response.ok || !data?.requestToken) throw new Error("Could not obtain a security token. Refresh and try again.");
  return data.requestToken as string;
}

async function request<T>(path: string, method = "GET", body?: unknown): Promise<T> {
  const headers = new Headers();
  if (body !== undefined) headers.set("Content-Type", "application/json");
  if (method !== "GET" && method !== "HEAD") headers.set("X-CSRF-TOKEN", await securityToken());
  const response = await fetch(API + path, {
    method, headers, body: body === undefined ? undefined : JSON.stringify(body),
    credentials: "include", cache: "no-store"
  });
  const data = response.status === 204 ? null : await response.json().catch(() => null);
  if (!response.ok) {
    const validation = data?.errors ? Object.values(data.errors).flat().join(" ") : "";
    throw new Error(data?.error || data?.detail || validation || data?.title || `Request failed (${response.status})`);
  }
  return data as T;
}

function formatSize(bytes: number): string {
  if (bytes < 1024 * 1024) return `${Math.round(bytes / 1024)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

export default function TeacherAvatarStudio({ defaultName }: { defaultName: string }) {
  const [state, setState] = useState<AvatarState | null>(null);
  const [displayName, setDisplayName] = useState(defaultName);
  const [language, setLanguage] = useState("English");
  const [mediaType, setMediaType] = useState<"photo" | "video">("photo");
  const [file, setFile] = useState<File | null>(null);
  const [consentChecked, setConsentChecked] = useState(false);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");

  const load = useCallback(async () => {
    const data = await request<AvatarState>(BASE);
    setState(data);
    if (data.profile) {
      setDisplayName(data.profile.displayName);
      setLanguage(data.profile.teachingLanguage);
    }
  }, []);

  useEffect(() => {
    void Promise.resolve().then(() => load())
      .catch(e => setError(e instanceof Error ? e.message : "Could not load avatar profile."))
      .finally(() => setLoading(false));
  }, [load]);

  async function saveProfile(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setBusy(true); setError(""); setNotice("");
    try {
      await request(BASE + "/profile", "PUT", { displayName, teachingLanguage: language });
      await load();
      setNotice("Teacher avatar profile saved.");
    } catch (e) { setError(e instanceof Error ? e.message : "Could not save profile."); }
    finally { setBusy(false); }
  }

  async function grantConsent() {
    setBusy(true); setError(""); setNotice("");
    try {
      await request(BASE + "/consent", "POST", { consentGiven: true });
      setConsentChecked(false);
      await load();
      setNotice("Consent recorded. You can now upload your own approved photo/video.");
    } catch (e) { setError(e instanceof Error ? e.message : "Could not record consent."); }
    finally { setBusy(false); }
  }

  async function revokeConsent() {
    if (!window.confirm("Revoke consent? New uploads will be blocked and queued avatar jobs will be stopped. Existing files remain until you delete them.")) return;
    setBusy(true); setError(""); setNotice("");
    try {
      await request(BASE + "/consent/revoke", "POST", {});
      await load();
      setNotice("Consent revoked. No further avatar processing is permitted.");
    } catch (e) { setError(e instanceof Error ? e.message : "Could not revoke consent."); }
    finally { setBusy(false); }
  }

  async function uploadMedia(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!file) { setError("Choose a file first."); return; }
    setBusy(true); setError(""); setNotice("");
    try {
      const form = new FormData();
      form.append("file", file);
      form.append("mediaType", mediaType);
      const response = await fetch(API + BASE + "/media", {
        method: "POST",
        headers: { "X-CSRF-TOKEN": await securityToken() },
        body: form,
        credentials: "include",
        cache: "no-store"
      });
      const data = await response.json().catch(() => null);
      if (!response.ok) throw new Error(data?.error || data?.detail || `Upload failed (${response.status})`);
      setFile(null);
      const input = document.getElementById("teacher-avatar-file") as HTMLInputElement | null;
      if (input) input.value = "";
      await load();
      setNotice("Media uploaded to private application storage. It has not been processed into an avatar.");
    } catch (e) { setError(e instanceof Error ? e.message : "Upload failed."); }
    finally { setBusy(false); }
  }

  async function deleteMedia(id: string) {
    if (!window.confirm("Permanently delete this uploaded source file?")) return;
    setBusy(true); setError(""); setNotice("");
    try {
      await request(BASE + "/media/" + id, "DELETE");
      await load();
      setNotice("Source media deleted.");
    } catch (e) { setError(e instanceof Error ? e.message : "Could not delete media."); }
    finally { setBusy(false); }
  }

  if (loading) return <section className="ts-avatar-studio"><p>Loading your avatar setup…</p></section>;

  const consentActive = state?.profile?.consentActive === true;
  return <section className="ts-avatar-studio">
    <div className="ts-avatar-intro">
      <div className="ts-avatar-symbol">VT</div>
      <div><span className="ts-status">PHASE 1 · PROFILE & SOURCE MEDIA</span><h3>Create your virtual teacher identity</h3><p>Set up your teaching identity, confirm that you have rights to use the likeness media, and upload source files to private application storage. Avatar model training and video rendering are the next integration stage.</p></div>
    </div>

    {error && <p className="ts-alert error" role="alert">{error}</p>}
    {notice && <p className="ts-alert success" role="status">{notice}</p>}

    <form className="ts-avatar-form" onSubmit={saveProfile}>
      <div className="ts-avatar-section-title"><div><span>01</span><h4>Teacher profile</h4></div><small>Saved to your account</small></div>
      <label>Avatar display name<input value={displayName} onChange={e => setDisplayName(e.target.value)} minLength={2} maxLength={120} required placeholder="Name shown to students"/></label>
      <label>Teaching language<select value={language} onChange={e => setLanguage(e.target.value)}><option>English</option><option>Hindi</option><option>Hinglish</option><option>Other</option></select></label>
      <button className="ts-primary" disabled={busy || displayName.trim().length < 2}>{busy ? "Saving…" : "Save teacher profile"}</button>
    </form>

    <div className="ts-avatar-consent">
      <div className="ts-avatar-section-title"><div><span>02</span><h4>Likeness permission</h4></div><span className={consentActive ? "ts-status published" : "ts-status"}>{consentActive ? "CONSENT ACTIVE" : "CONSENT REQUIRED"}</span></div>
      <p>{CONSENT_COPY}</p>
      {consentActive ? <button className="ts-secondary" disabled={busy} onClick={() => void revokeConsent()}>Revoke consent</button> : <>
        <label className="ts-consent-check"><input type="checkbox" checked={consentChecked} onChange={e => setConsentChecked(e.target.checked)}/><span>I have read and agree to the likeness-use consent above.</span></label>
        <button className="ts-primary" disabled={busy || !consentChecked || !state?.profile} onClick={() => void grantConsent()}>{busy ? "Recording…" : "Give consent"}</button>
        {!state?.profile && <small>Save your teacher profile before giving consent.</small>}
      </>}
    </div>

    <form className="ts-avatar-upload" onSubmit={uploadMedia}>
      <div className="ts-avatar-section-title"><div><span>03</span><h4>Upload source media</h4></div><small>{state?.media.length ?? 0} / 10 files</small></div>
      <p>Upload only media you own or are authorised to use. Files are stored outside the public website folder and are not served as public URLs. Photo limit: 15 MB. Video limit: 100 MB.</p>
      <div className="ts-upload-controls">
        <label>Media type<select value={mediaType} onChange={e => { setMediaType(e.target.value as "photo" | "video"); setFile(null); }}><option value="photo">Photo</option><option value="video">Video</option></select></label>
        <label className="ts-file-picker">Choose {mediaType}<input id="teacher-avatar-file" type="file" accept={mediaType === "photo" ? "image/jpeg,image/png,image/webp,.jpg,.jpeg,.png,.webp" : "video/mp4,video/webm,.mp4,.webm"} onChange={e => setFile(e.target.files?.[0] ?? null)} /></label>
      </div>
      {file && <p className="ts-selected-file">{file.name} · {formatSize(file.size)}</p>}
      <button className="ts-primary" disabled={busy || !file || !consentActive || (state?.media.length ?? 0) >= 10}>{busy ? "Uploading…" : "Upload source media"}</button>
      {!consentActive && <small>Save your profile and give consent before uploading.</small>}
    </form>

    <div className="ts-avatar-assets">
      <div className="ts-avatar-section-title"><div><span>04</span><h4>Your source media</h4></div></div>
      {state?.media.length ? <div className="ts-avatar-media-list">{state.media.map(item => <article key={item.id}><div><strong>{item.originalFileName}</strong><span>{item.mediaType.toUpperCase()} · {formatSize(item.sizeBytes)} · {new Date(item.uploadedAtUtc).toLocaleString()}</span><small>Stored securely · not yet used to create an avatar</small></div><button className="ts-secondary" disabled={busy} onClick={() => void deleteMedia(item.id)}>Delete</button></article>)}</div> : <p className="ts-avatar-empty">No source media uploaded yet.</p>}
    </div>

    <div className="ts-avatar-jobs">
      <div className="ts-avatar-section-title"><div><span>05</span><h4>Avatar processing status</h4></div></div>
      {state?.jobs.length ? state.jobs.map(job => <article key={job.id}><div><strong>{job.jobType}</strong><span>{job.status} · {job.provider}</span><p>{job.message}</p></div></article>) : <p className="ts-avatar-empty">No processing jobs yet. Uploading media will create a tracking record.</p>}
      <p className="ts-avatar-provider-note">The avatar-generation engine is not connected yet. Uploading stores your source files and creates a status record only; it does not train a model, clone a face or generate a video.</p>
    </div>
  </section>;
}
