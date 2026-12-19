"use client";
import Link from "next/link";
import { useEffect, useState, type FormEvent } from "react";

const API=(process.env.NEXT_PUBLIC_PLATFORM_API_URL??"http://localhost:8080").replace(/\/$/,"");
export default function ResetPasswordPage(){
 const [email,setEmail]=useState("");const [password,setPassword]=useState("");const [confirm,setConfirm]=useState("");
 const [showPassword,setShowPassword]=useState(false);const [message,setMessage]=useState("");const [error,setError]=useState("");const [busy,setBusy]=useState(false);
 useEffect(()=>{const params=new URLSearchParams(window.location.search);setEmail(params.get("email")??"");},[]);
 async function submit(e:FormEvent<HTMLFormElement>){
  e.preventDefault();setError("");setMessage("");
  if(password!==confirm){setError("Passwords do not match.");return;}
  const token=new URLSearchParams(window.location.search).get("token")??"";
  if(!token){setError("This reset link is missing its token. Request a new one.");return;}
  setBusy(true);
  try{
   const cr=await fetch(API+"/api/v1/auth/csrf",{credentials:"include",cache:"no-store"});
   const cd=await cr.json();if(!cr.ok)throw new Error("Could not start a secure request.");
   const r=await fetch(API+"/api/v1/auth/reset-password",{method:"POST",credentials:"include",headers:{"Content-Type":"application/json","X-CSRF-TOKEN":cd.requestToken},body:JSON.stringify({email,token,newPassword:password})});
   const d=await r.json().catch(()=>({}));if(!r.ok)throw new Error(d.detail??d.error??(d.errors?Object.values(d.errors).flat().join(" "):"Could not reset password."));
   setMessage(d.message??"Password reset successfully. You can now sign in.");
   setPassword("");setConfirm("");
  }catch(x){setError(x instanceof Error?x.message:"Request failed.");}finally{setBusy(false);}
 }
 return <main className="public-page"><section className="public-card"><Link href="/" className="public-brand">← Virtual Teacher</Link><p className="eyebrow">SECURE ACCOUNT RECOVERY</p><h1>Choose a new password</h1><p>Use the secure link from your reset email. Your email address is filled in from that link.</p><form className="public-form" onSubmit={submit}>
  <label>Email address<input type="email" value={email} onChange={e=>setEmail(e.target.value)} required maxLength={256} autoComplete="email"/></label>
  <label>New password<div className="password-control"><input type={showPassword?"text":"password"} value={password} onChange={e=>setPassword(e.target.value)} required minLength={10} maxLength={128} autoComplete="new-password"/><button type="button" aria-label={showPassword?"Hide password":"Show password"} aria-pressed={showPassword} onClick={()=>setShowPassword(v=>!v)}>{showPassword?"Hide":"Show"}</button></div></label>
  <label>Confirm password<div className="password-control"><input type={showPassword?"text":"password"} value={confirm} onChange={e=>setConfirm(e.target.value)} required minLength={10} maxLength={128} autoComplete="new-password"/><button type="button" aria-label={showPassword?"Hide password":"Show password"} aria-pressed={showPassword} onClick={()=>setShowPassword(v=>!v)}>{showPassword?"Hide":"Show"}</button></div></label>
  <button type="submit" disabled={busy}>{busy?"Updating…":"Reset password"}</button>
 </form>{message&&<p className="public-success" role="status">{message}</p>}{error&&<p className="public-error" role="alert">{error}</p>}<Link href="/owner">Return to sign in</Link></section></main>;
}
