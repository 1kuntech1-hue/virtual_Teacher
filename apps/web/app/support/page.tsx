"use client";
import Link from "next/link";
import { useState, type FormEvent } from "react";
const API=(process.env.NEXT_PUBLIC_PLATFORM_API_URL??"http://localhost:8080").replace(/\/$/,"");
export default function SupportPage(){
 const [name,setName]=useState("");const [email,setEmail]=useState("");const [subject,setSubject]=useState("");const [message,setMessage]=useState("");const [ticket,setTicket]=useState("");const [error,setError]=useState("");const [busy,setBusy]=useState(false);
 async function submit(e:FormEvent<HTMLFormElement>){e.preventDefault();setBusy(true);setError("");setTicket("");try{
  const cr=await fetch(API+"/api/v1/auth/csrf",{credentials:"include",cache:"no-store"});const cd=await cr.json();if(!cr.ok)throw new Error("Could not start a secure request.");
  const r=await fetch(API+"/api/v1/support/requests",{method:"POST",credentials:"include",headers:{"Content-Type":"application/json","X-CSRF-TOKEN":cd.requestToken},body:JSON.stringify({name,email,subject,message})});
  const d=await r.json().catch(()=>({}));if(!r.ok)throw new Error(d.detail??d.error??"Could not submit your request.");setTicket(d.ticketId??"Submitted");setName("");setEmail("");setSubject("");setMessage("");
 }catch(x){setError(x instanceof Error?x.message:"Request failed.");}finally{setBusy(false);}}
 return <main className="public-page"><section className="public-card public-card-wide"><Link href="/" className="public-brand">← Virtual Teacher</Link><p className="eyebrow">WE ARE HERE TO HELP</p><h1>Contact support</h1><p>Send us a question or describe the issue you are facing. A support request will be recorded for the team.</p><form className="public-form" onSubmit={submit}><label>Your name<input value={name} onChange={e=>setName(e.target.value)} required minLength={2} maxLength={120}/></label><label>Email address<input type="email" value={email} onChange={e=>setEmail(e.target.value)} required maxLength={256}/></label><label>Subject<input value={subject} onChange={e=>setSubject(e.target.value)} required minLength={3} maxLength={160}/></label><label>How can we help?<textarea value={message} onChange={e=>setMessage(e.target.value)} required minLength={10} maxLength={5000} rows={6}/></label><button type="submit" disabled={busy}>{busy?"Submitting…":"Submit support request"}</button></form>{ticket&&<p className="public-success" role="status">Request received. Ticket ID: {ticket}</p>}{error&&<p className="public-error" role="alert">{error}</p>}</section></main>;
}
