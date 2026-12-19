"use client";
import Link from "next/link";
import { useEffect, useState, type FormEvent } from "react";

const API=(process.env.NEXT_PUBLIC_PLATFORM_API_URL??"http://localhost:8080").replace(/\/$/,"");
export default function ResetPasswordPage(){
 const [email,setEmail]=useState("");const [token,setToken]=useState("");
 useEffect(()=>{const params=new URLSearchParams(window.location.search);setEmail(params.get("email")??"");setToken(params.get("token")??"");},[]);const [password,setPassword]=useState("");const [confirm,setConfirm]=useState("");const [message,setMessage]=useState("");const [error,setError]=useState("");const [busy,setBusy]=useState(false);
 async function submit(e:FormEvent<HTMLFormElement>){e.preventDefault();setError("");setMessage("");if(password!==confirm){setError("Passwords do not match.");return;}setBusy(true);try{
  const cr=await fetch(API+"/api/v1/auth/csrf",{credentials:"include",cache:"no-store"});const cd=await cr.json();if(!cr.ok)throw new Error("Could not start a secure request.");
  const r=await fetch(API+"/api/v1/auth/reset-password",{method:"POST",credentials:"include",headers:{"Content-Type":"application/json","X-CSRF-TOKEN":cd.requestToken},body:JSON.stringify({email,token,newPassword:password})});
  const d=await r.json().catch(()=>({}));if(!r.ok)throw new Error(d.detail??d.error??"Could not reset password.");setMessage(d.message??"Password reset successfully.");
 }catch(x){setError(x instanceof Error?x.message:"Request failed.");}finally{setBusy(false);}}
 return <main className="public-page"><section className="public-card"><Link href="/" className="public-brand">← Virtual Teacher</Link><p className="eyebrow">SECURE ACCOUNT RECOVERY</p><h1>Choose a new password</h1>{!token&&<p className="public-error">This reset link is missing its token. Request a new one.</p>}<form className="public-form" onSubmit={submit}><label>Email address<input type="email" value={email} onChange={e=>setEmail(e.target.value)} required maxLength={256}/></label><label>New password<input type="password" value={password} onChange={e=>setPassword(e.target.value)} required minLength={10} maxLength={128} autoComplete="new-password"/></label><label>Confirm password<input type="password" value={confirm} onChange={e=>setConfirm(e.target.value)} required minLength={10} maxLength={128} autoComplete="new-password"/></label><button type="submit" disabled={busy||!token}>{busy?"Updating…":"Reset password"}</button></form>{message&&<p className="public-success" role="status">{message}</p>}{error&&<p className="public-error" role="alert">{error}</p>}<Link href="/owner">Return to sign in</Link></section></main>;
}
