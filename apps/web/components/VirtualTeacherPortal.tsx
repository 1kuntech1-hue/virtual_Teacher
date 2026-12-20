"use client";

import { FormEvent, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";

const API=(process.env.NEXT_PUBLIC_PLATFORM_API_URL??"http://localhost:8080").replace(/\/$/,"");
type AuthResult={id:string;email:string;displayName:string;role:"Student"|"Teacher"|"Admin";memberships:{tenantId:string;tenantName:string;role:string}[]};
async function token(){const r=await fetch(API+"/api/v1/auth/csrf",{credentials:"include",cache:"no-store"});const d=await r.json();if(!r.ok)throw new Error(d.error??"Could not start a secure session.");return d.requestToken as string;}
async function post<T>(path:string,body:unknown):Promise<T>{const csrf=await token();const r=await fetch(API+path,{method:"POST",credentials:"include",cache:"no-store",headers:{"Content-Type":"application/json","X-CSRF-TOKEN":csrf},body:JSON.stringify(body)});const d=await r.json().catch(()=>null);if(!r.ok)throw new Error(d?.error??d?.detail??d?.title??"Request failed.");return d as T;}
export default function VirtualTeacherPortal(){
 const router=useRouter();const [mode,setMode]=useState<"signin"|"signup">("signin");const [name,setName]=useState("");const [email,setEmail]=useState("");const [password,setPassword]=useState("");const [confirm,setConfirm]=useState("");const [show,setShow]=useState(false);const [remember,setRemember]=useState(true);const [busy,setBusy]=useState(false);const [error,setError]=useState("");const [notice,setNotice]=useState("");
 async function submit(e:FormEvent){e.preventDefault();setBusy(true);setError("");setNotice("");try{
  if(mode==="signup"&&password!==confirm)throw new Error("Passwords do not match.");
  const result=await post<AuthResult>(mode==="signin"?"/api/v1/auth/login":"/api/v1/auth/register",mode==="signin"?{email,password,rememberMe:remember}:{email,password,displayName:name});
  const role=result.role==="Admin"?"admin":result.role==="Teacher"?"teacher":"student";
  router.replace("/"+role);router.refresh();
 }catch(e){setError(e instanceof Error?e.message:"Unable to continue.");}finally{setBusy(false);}}
 return <main className="auth-experience">
  <header className="auth-site-header"><Link href="/" className="auth-site-brand"><span className="auth-brand-mark">VT</span><span><strong>Virtual Teacher</strong><small>Learn · Practice · Grow</small></span></Link><nav aria-label="Main navigation"><Link href="/courses">Courses</Link><Link href="/features">Features</Link><Link href="/support">Support</Link><Link href="/about">About</Link></nav></header>
  <aside className="auth-visual"><div className="auth-visual-top"><span className="auth-brand-mark">VT</span><span className="auth-brand-name">VIRTUAL TEACHER</span><span className="auth-live"><i/> AI-POWERED LEARNING</span></div><div className="teacher-stage" aria-hidden="true"><div className="teacher-glow"/><img className="teacher-portrait" src="/images/virtual-teacher-left-panel.png" alt="Virtual Teacher learning experience"/><div className="teacher-caption"><span className="teacher-caption-kicker">YOUR PERSONAL AI TEACHER</span><strong>Learn from a virtual teacher.<br/>At your pace. Your way.</strong><span>Structured courses or real-time teaching, whenever you need it.</span></div></div><div className="auth-visual-footer"><span>Teacher-created. AI-powered. Student-focused.</span><span>01 / 04</span></div></aside>
  <section className="auth-form-side"><div className="auth-form-wrap"><div className="auth-mobile-brand"><span className="auth-brand-mark">VT</span><span>VIRTUAL TEACHER</span></div><p className="eyebrow">{mode==="signin"?"WELCOME BACK":"START LEARNING"}</p><h2>{mode==="signin"?"Welcome back.":"Create your student account."}</h2><p className="auth-subtitle">{mode==="signin"?"Sign in once. We’ll open the right workspace for your account.":"Join Virtual Teacher and start learning with AI-powered courses."}</p>
  <div className="auth-tabs" role="tablist" aria-label="Authentication"><button type="button" role="tab" aria-selected={mode==="signin"} className={mode==="signin"?"selected":""} onClick={()=>{setMode("signin");setError("");}}>Sign in</button><button type="button" role="tab" aria-selected={mode==="signup"} className={mode==="signup"?"selected":""} onClick={()=>{setMode("signup");setError("");}}>Create account</button></div>
  <form className="auth-fields" onSubmit={submit}>{mode==="signup"&&<label>Your full name<input value={name} onChange={e=>setName(e.target.value)} required minLength={2} maxLength={120} autoComplete="name" placeholder="Your name"/></label>}
  <label>Email address<input type="email" value={email} onChange={e=>setEmail(e.target.value)} required maxLength={256} autoComplete="email" placeholder="you@example.com"/></label>
  <label>Password<div className="password-control"><input type={show?"text":"password"} value={password} onChange={e=>setPassword(e.target.value)} required minLength={mode==="signup"?10:1} maxLength={128} autoComplete={mode==="signup"?"new-password":"current-password"} placeholder={mode==="signup"?"At least 10 characters":"Enter your password"}/><button type="button" onClick={()=>setShow(v=>!v)} aria-label={show?"Hide password":"Show password"}>{show?"Hide":"Show"}</button></div></label>
  {mode==="signup"&&<label>Confirm password<div className="password-control"><input type={show?"text":"password"} value={confirm} onChange={e=>setConfirm(e.target.value)} required minLength={10} maxLength={128} autoComplete="new-password" placeholder="Re-enter your password"/></div></label>}
  {mode==="signin"&&<div className="auth-options"><label className="remember-option"><input type="checkbox" checked={remember} onChange={e=>setRemember(e.target.checked)}/> Remember me</label><Link href="/forgot-password" className="auth-muted-link">Forgot password?</Link></div>}
  {mode==="signup"&&<p className="auth-signup-note">Public registration creates a Student account. Teacher and Admin access is granted by an authorised administrator.</p>}
  <button type="submit" className="auth-primary" disabled={busy} aria-busy={busy}>{busy?"Please wait…":mode==="signin"?"Sign in":"Create student account"} <span>→</span></button></form>
  {error&&<p className="auth-feedback error" role="alert">{error}</p>}{notice&&<p className="auth-feedback success" role="status">{notice}</p>}<p className="auth-terms">Your account role is verified by the platform. The login page does not let users choose or impersonate a role.</p></div></section>
 </main>;
}
