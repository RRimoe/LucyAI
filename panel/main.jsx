import React, { useEffect, useState } from "react";
import { createRoot } from "react-dom/client";
import { invoke } from "@tauri-apps/api/core";
import "./style.css";

function Panel() {
  const [config, setConfig] = useState(null);
  const [notice, setNotice] = useState("");
  useEffect(() => {
    let live = true;
    const sync = () => invoke("state").then(next => {
      if (live) setConfig(prev => prev ? {...prev, installed: next.installed} : next);
    }).catch(error => setNotice(String(error)));
    sync();
    const id = setInterval(sync, 3000);
    return () => { live = false; clearInterval(id); };
  }, []);
  async function send(message, changes = {}) {
    try {
      await invoke("send", {message});
      setConfig(old => ({...old, ...changes}));
      setNotice(message === "install" ? "Segui l’installazione nella finestra aperta." : "");
    } catch (error) { setNotice(String(error)); }
  }
  if (!config) return <p>{notice || "Controllo i modelli…"}</p>;
  const {voice, duplex, installed} = config;
  return <>
    <header><img src="lucy.svg" alt="" width="90"/>
      <div><small>LUCYAI　/　0.2</small><h1>Voce e ascolto</h1>
      <p>Le scelte valgono per questa sessione.</p></div></header>
    <section>
      <h2>La mia voce</h2>
      <div className="row">{(installed ? [["if_sara","Sara"],["im_nicola","Nicola"],["mute","Muta"]] :
        [["if_sara","Windows"],["mute","Muta"]]).map(([key,title]) =>
        <button key={key} aria-pressed={voice===key} onClick={() => send(key,{voice:key})}>{title}</button>)}</div>
      <div className="row"><button className="play" disabled={voice==="mute"} onClick={() => send("preview")}>▶　Prova la voce</button>
      <button onClick={() => send("stop")}>■　Ferma</button></div>
    </section>
    <section>
      <h2>Modelli locali <span>{installed ? "Pronti" : "Da installare"}</span></h2>
      <p>Silero rileva la voce, Parakeet trascrive e Kokoro legge le risposte in italiano.</p>
      {installed ? <>
        <label><input type="checkbox" checked={duplex}
          onChange={e => send(e.target.checked ? "duplex" : "single", {duplex:e.target.checked})}/>
          Interrompimi parlando</label>
        <p>Durante le risposte vocali il microfono resta attivo. Usa le cuffie per evitare l’eco.</p>
      </> : <>
        <button className="play" onClick={() => send("install")}>Installa i modelli　↓</button>
        <p>Circa 1 GB di download. Richiede Python 3.11 o 3.12 a 64 bit.</p>
      </>}
    </section>
    <footer><b>Ctrl + Alt + V</b>　Parla con me　　 <b>Ctrl + Alt + X</b>　Stop</footer>
    <div role="status">{notice}</div>
  </>;
}
createRoot(document.getElementById("root")).render(<Panel/>);
