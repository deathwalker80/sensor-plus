const italian = (navigator.language || "").toLowerCase().startsWith("it");
document.documentElement.lang = italian ? "it" : "en";
const L = (it, en) => italian ? it : en;
const $ = id => document.getElementById(id);
// text is always put in as text: names come from the hardware and from the user
function el(tag, cls, ...inside) {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  e.append(...inside.filter(x => x != null));
  return e;
}
function draw(tag, attributes, text) {
  const e = document.createElementNS("http://www.w3.org/2000/svg", tag);
  for (const k in attributes) e.setAttribute(k, attributes[k]);
  if (text != null) e.textContent = text;
  return e;
}
const num = (v, digits = 0) => v == null ? "--" : v.toFixed(digits);
const deg = v => num(v) + "°";
function size(b) {
  if (b == null) return "--";
  return b >= 1e12 ? num(b / 1e12, 1) + " TB" : num(b / 1e9) + " GB";
}
// memory is counted in units of 1024
const gib = b => num(b / 1073741824, 1);
function amount(v, unit) {
  if (v == null) return "--";
  return num(v, unit === "V" ? 2 : 0) + (unit === "%" || unit === "°C" ? unit : " " + unit);
}
const clock = d => d.toLocaleTimeString(italian ? "it-IT" : "en-GB", { hour: "2-digit", minute: "2-digit" });
const day = d => d.toLocaleDateString(italian ? "it-IT" : "en-GB", { day: "2-digit", month: "2-digit" });
function since(s) {
  const d = Math.floor(s / 86400), h = Math.floor(s % 86400 / 3600), m = Math.floor(s % 3600 / 60);
  return d ? d + L(" g ", " d ") + h + " h" : h ? h + " h " + m + " min" : m + " min";
}

function reason(f) {
  const v = amount(f.value, f.unit), l = amount(f.limit, f.unit);
  switch (f.code) {
    case "too-high": return L(`${f.name}: ${v}, oltre la soglia di ${l}`, `${f.name}: ${v}, above its limit of ${l}`);
    case "too-low": return L(`${f.name}: ${v}, sotto il minimo di ${l}`, `${f.name}: ${v}, below its minimum of ${l}`);
    case "cpu-hot": return L(`Processore molto caldo: ${v}`, `Processor very hot: ${v}`);
    case "gpu-hot": return L(`Scheda video molto calda: ${v}`, `Graphics card very hot: ${v}`);
    case "disk-hot": return L(`Disco molto caldo, ${f.name}: ${v}`, `Disk very hot, ${f.name}: ${v}`);
    case "disk-bad": return L(`Disco in cattivo stato, ${f.name}: salva subito i dati`, `Disk in bad health, ${f.name}: save its data now`);
    case "disk-caution": return L(`Disco da tenere d'occhio, ${f.name}`, `Disk to keep an eye on, ${f.name}`);
    case "disk-worse": return L(`Disco peggiorato negli ultimi 7 giorni, ${f.name}`, `Disk got worse in the last 7 days, ${f.name}`);
    case "hardware-errors": return L(`Errori hardware segnalati da Windows negli ultimi 7 giorni: ${f.value}`, `Hardware errors told by Windows in the last 7 days: ${f.value}`);
    case "disk-full": return L(`Disco quasi pieno, ${f.name}: ${v}`, `Disk almost full, ${f.name}: ${v}`);
    case "memory-full": return L(`Memoria quasi piena: ${v}`, `Memory almost full: ${v}`);
    case "no-driver": return L("Manca il driver PawnIO: temperature e ventole non si leggono tutte", "The PawnIO driver is missing: not all temperatures and fans can be read");
    case "fans-unread": return L("La scheda madre non lascia leggere le ventole", "The motherboard does not let the fans be read");
    case "no-readings": return f.value == null ? L(`Letture ferme: ${f.name}`, `Readings stopped: ${f.name}`)
      : L(`Letture ferme da ${since(f.value)}`, `Readings stopped for ${since(f.value)}`);
    default: return f.name;
  }
}

const words = {
  good: L("Tutto a posto", "All good"), warning: L("Da controllare", "Needs a look"), alarm: L("Allarme", "Alarm"),
  starting: L("In avvio, prima lettura in corso", "Starting, first reading in progress"), lost: L("Il PC non risponde", "The PC does not answer")
};
const signs = { good: "M15 25l6 6 12-13", warning: "M24 13v14M24 34v.1", alarm: "M24 13v14M24 34v.1", starting: "M24 13v11l7 5", lost: "M16 16l16 16M32 16L16 32" };
async function get(path) {
  const stop = new AbortController(), timer = setTimeout(() => stop.abort(), 8000);
  try {
    const r = await fetch(path, { signal: stop.signal, cache: "no-store" });
    if (!r.ok) throw new Error(r.status);
    return await r.json();
  } finally {
    clearTimeout(timer);
  }
}
