import React, { useEffect, useState } from "react";
import { createRoot } from "react-dom/client";
import { invoke } from "@tauri-apps/api/core";
import "./style.css";

const MODES = [
  ["observe", "Osserva", "Observe",
    "Ti dico cosa c’è sotto il puntatore, senza guidarti.", "I tell you what is under the pointer, without guiding you."],
  ["guide", "Guidami", "Guide me",
    "Ti mostro dove cliccare e aspetto il tuo clic.", "I show you where to click and wait for your click."],
  ["act", "Agisci", "Act",
    "Posso premere io il comando, dopo la tua conferma.", "I can press the command for you, after you confirm."],
];

function Panel() {
  const [config, setConfig] = useState(null);
  const [llm, setLlm] = useState(null);
  const [notice, setNotice] = useState("");
  useEffect(() => {
    let live = true;
    const sync = () => {
      invoke("state").then(next => {
        if (live) setConfig(prev => prev ? {...prev, installed: next.installed} : next);
      }).catch(error => setNotice(String(error)));
      invoke("llm").then(next => { if (live) setLlm(next); }).catch(() => {});
    };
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
  const {voice, duplex, installed, mode} = config;
  const speakers = en ? [["af_heart","Heart"],["am_michael","Michael"]] :
    [["if_sara","Sara"],["im_nicola","Nicola"]];
  const options = installed ? speakers : [[speakers[0][0],"Windows"]];
  const current = MODES.find(([key]) => key === mode) || MODES[1];
  const llmState = !llm?.configured ? t("Non installato","Not installed") :
    llm.reachable ? t("Attivo","Running") : llm.managed ? t("Pronto","Ready") : t("Non raggiungibile","Not reachable");
  return <>
    <header><img src="lucy.svg" alt="" width="90"/>
      <div><small>LUCYAI</small><h1>{t("Voce e ascolto","Voice and listening")}</h1>
      <p>{t("Lucy ricorda le tue scelte.","Lucy remembers your choices.")}</p></div></header>
    <section>
      <h2>{t("Come ti aiuto","How I help")}</h2>
      <div className="row" role="radiogroup" aria-label={t("Modalità","Mode")}>{MODES.map(([key, it, english]) =>
        <button key={key} role="radio" aria-checked={mode===key} aria-pressed={mode===key}
          onClick={() => send("mode-" + key, {mode:key})}>{t(it, english)}</button>)}</div>
      <p>{t(current[3], current[4])}</p>
      {mode === "act" && <p className="warn">⚠　{t(
        "In Agisci Lucy può cliccare al posto tuo. Controlla sempre cosa ti propone prima di confermare, soprattutto con soldi, email e file.",
        "In Act mode Lucy can click for you. Always check what Lucy proposes before you confirm, especially with money, email and files.")}</p>}
      <div className="row"><button onClick={() => send("log")}>{t("Apri registro azioni","Open action log")}</button></div>
    </section>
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
        <p>{t("Circa 1 GB di download. Nessun Python da installare: Lucy ha il suo.","About 1 GB to download. No Python to install: Lucy includes its own.")}</p>
      </>}
    </section>
    <section>
      <h2>{t("Modello linguistico (facoltativo)","Language model (optional)")} <span>{llmState}</span></h2>
      {llm?.configured ? <p>{(llm.model || t("modello locale","local model")) + (llm.profile ? " · " + llm.profile : "") + "　" +
        (llm.reachable ? t("Risponde sul tuo PC, senza internet.","Answering on your PC, without internet.") :
         llm.managed ? t("Lucy lo avvia quando serve.","Lucy starts it when needed.") :
         t("Avvia il tuo server locale.","Start your local server."))}</p>
      : <p>{t("Aiuta Lucy a capire le richieste più libere. Per installarlo apri InstallaModello.cmd nella cartella di Lucy: circa 1,3-6 GB secondo il PC.",
              "Helps Lucy understand freer requests. To install it, open InstallModel.cmd in the Lucy folder: about 1.3-6 GB depending on the PC.")}</p>}
    </section>
    <footer><b>Ctrl + Alt + V</b>　{t("Parla con me","Talk to me")}　　 <b>Ctrl + Alt + X</b>　Stop</footer>
    <div role="status">{notice}</div>
  </>;
}
createRoot(document.getElementById("root")).render(<Panel/>);
