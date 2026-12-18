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
  const en = config?.english;
  const t = (it, english) => en ? english : it;
  useEffect(() => { document.documentElement.lang = en ? "en" : "it"; }, [en]);
  async function send(message, changes = {}) {
    try {
      await invoke("send", {message});
      setConfig(old => ({...old, ...changes}));
      setNotice(message === "install" ? t("Segui l’installazione nella finestra aperta.", "Follow the steps in the installer window.") : "");
    } catch (error) { setNotice(String(error)); }
  }
  if (!config) return <p>{notice || "LucyAI…"}</p>;
  const {voice, duplex, installed} = config;
  const speakers = en ? [["af_heart","Heart"],["am_michael","Michael"]] :
    [["if_sara","Sara"],["im_nicola","Nicola"]];
  const options = installed ? speakers : [[speakers[0][0],"Windows"]];
  return <>
    <header><img src="lucy.svg" alt="" width="90"/>
      <div><small>LUCYAI　/　0.2</small><h1>{t("Voce e ascolto","Voice and listening")}</h1>
      <p>{t("Le scelte valgono per questa sessione.","Settings apply to this session.")}</p></div></header>
    <section>
      <h2>{t("La mia voce","Choose a voice")}</h2>
      <div className="row">{[...options, ["mute",t("Muta","Mute")]].map(([key,title]) =>
        <button key={key} aria-pressed={voice===key} onClick={() => send(key,{voice:key})}>{title}</button>)}</div>
      <div className="row"><button className="play" disabled={voice==="mute"} onClick={() => send("preview")}>▶　{t("Prova la voce","Try voice")}</button>
      <button onClick={() => send("stop")}>■　{t("Ferma","Stop")}</button></div>
    </section>
    <section>
      <h2>{t("Modelli locali","Local models")} <span>{installed ? t("Pronti","Ready") : t("Da installare","Not installed")}</span></h2>
      <p>{t("Silero rileva la voce, Parakeet trascrive e Kokoro legge le risposte in italiano.","Silero detects speech, Parakeet transcribes it and Kokoro reads my replies in English.")}</p>
      {installed ? <>
        <label><input type="checkbox" checked={duplex}
          onChange={e => send(e.target.checked ? "duplex" : "single", {duplex:e.target.checked})}/>
          {t("Interrompimi parlando","Interrupt me by speaking")}</label>
        <p>{t("Durante le risposte vocali il microfono resta attivo. Usa le cuffie per evitare l’eco.","The microphone stays on during spoken replies. Use headphones to prevent echo.")}</p>
      </> : <>
        <button className="play" onClick={() => send("install")}>{t("Installa i modelli","Install models")}　↓</button>
        <p>{t("Circa 1 GB di download. Richiede Python 3.11 o 3.12 a 64 bit.","About 1 GB to download. Requires 64-bit Python 3.11 or 3.12.")}</p>
      </>}
    </section>
    <footer><b>Ctrl + Alt + V</b>　{t("Parla con me","Talk to me")}　　 <b>Ctrl + Alt + X</b>　Stop</footer>
    <div role="status">{notice}</div>
  </>;
}
createRoot(document.getElementById("root")).render(<Panel/>);
