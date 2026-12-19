"use client";
import Link from "next/link";
import { useState, type FormEvent } from "react";

const API=(process.env.NEXT_PUBLIC_PLATFORM_API_URL??"http://localhost:8080").replace(/\/$/,"");
export default function ForgotPasswordPage(){
 const [email,setEmail]=useState("");const [message,setMessage]=useState("");const [developmentLink,setDevelopmentLink]=useState("");const [error,setError]=useState("");const [busy,setBusy]=useState(false);
 async function submit(e:FormEvent<HTMLFormElement>){e.preventDefault();setBusy(true);setError("");setMessage("");setDevelopmentLink("");try{
  const cr=await fetch(API+"/api/v1/auth/csrf",{credentials:"include",cache:"no-store"});const cd=await cr.json();if(!cr.ok)throw new Error("Could not start a secure request.");
  const r=await fetch(API+"/api/v1/auth/forgot-password",{method:"POST",credentials:"include",headers:{"Content-Type":"application/json","X-CSRF-TOKEN":cd.requestToken},body:JSON.stringify({email})});
  const d=await r.json().catch(()=>({}));if(!r.ok){const validation=d.errors?Object.values(d.errors).flat().join(" "):"";throw new Error(d.detail??d.error??validation??d.title??"Password recovery is currently unavailable.");}setMessage(d.message??"If an account exists for that email, reset instructions will be sent.");setDevelopmentLink(d.developmentResetUrl??"");
 }catch(x){setError(x instanceof Error?x.message:"Request failed.");}finally{setBusy(false);}}
 return <main className="public-page"><section className="public-card"><Link href="/" className="public-brand">← Virtual Teacher</Link><p className="eyebrow">ACCOUNT RECOVERY</p><h1>Forgot your password?</h1><p>Enter the email address associated with your account. If it exists, we will send a secure reset link.</p><form className="public-form" onSubmit={submit}><label>Email address<input type="email" value={email} onChange={e=>setEmail(e.target.value)} required maxLength={256} autoComplete="email" placeholder="you@example.com"/></label><button type="submit" disabled={busy}>{busy?"Sending…":"Send reset link"}</button></form>{message&&<p className="public-success" role="status">{message}</p>}{developmentLink&&<p className="public-success" role="status">Local development reset link: <a href={developmentLink}>Open password reset</a></p>}{error&&<p className="public-error" role="alert">{error}</p>}<Link href="/owner">Back to sign in</Link></section></main>;
}
