import { api } from './api';

function descarregar(url: string, nome: string) {
  const a = document.createElement('a');
  a.href = url;
  a.download = nome;
  document.body.appendChild(a);
  a.click();
  document.body.removeChild(a);
}

/**
 * Faz download autenticado de um endpoint que devolve PDF e abre numa nova janela.
 * A janela abre-se logo (ainda dentro do toque/clique): depois do pedido ao servidor os browsers do
 * telemóvel já não deixam abrir janelas e o PDF "não fazia nada". Sem janela → descarrega.
 * Chamar diretamente no onClick, antes de qualquer outro await.
 */
export async function openPdfInNewTab(path: string): Promise<void> {
  const win = window.open('', '_blank');
  try {
    if (win) {
      win.document.title = 'A preparar o PDF…';
      win.document.body.innerHTML = '<p style="font-family:system-ui,sans-serif;padding:24px;color:#52525b">A preparar o PDF…</p>';
    }
  } catch { /* janela de outra origem — ignora */ }
  try {
    const resp = await api.get<Blob>(path, { responseType: 'blob' });
    const nome = nomeDoFicheiro(resp.headers?.['content-disposition'] as string | undefined);
    const url = URL.createObjectURL(resp.data);
    if (win && !win.closed) {
      // O visualizador de PDF do browser guarda um blob com um GUID como nome («f41bed92-….pdf»). Com o nome
      // que o servidor manda, a janela mostra o PDF com um botão «Guardar» que já sai com o nome certo.
      // No telemóvel o PDF dentro de iframe mostra mal (iOS só a 1.ª página) — aí abre direto, como antes.
      if (!(nome && !ehTatil() && mostrarComNome(win, url, nome))) win.location.href = url;
    } else descarregar(url, nome ?? '');
    setTimeout(() => URL.revokeObjectURL(url), 10 * 60_000);
  } catch (err) {
    win?.close();
    throw err;
  }
}

function nomeDoFicheiro(cd: string | undefined): string | null {
  if (!cd) return null;
  const utf8 = /filename\*=UTF-8''([^;]+)/i.exec(cd);
  if (utf8) {
    try { return decodeURIComponent(utf8[1].trim().replace(/^"|"$/g, '')); } catch { /* cai no filename= */ }
  }
  const simples = /filename="?([^";]+)"?/i.exec(cd);
  return simples ? simples[1].trim() : null;
}

function mostrarComNome(win: Window, url: string, nome: string): boolean {
  try {
    const d = win.document;
    d.title = nome;
    d.body.innerHTML = '';
    d.body.style.cssText = 'margin:0;display:flex;flex-direction:column;height:100vh;font-family:system-ui,sans-serif;background:#f4f4f5';
    const barra = d.createElement('div');
    barra.style.cssText = 'display:flex;align-items:center;gap:12px;padding:8px 14px;background:#18181b;color:#fafafa;font-size:14px';
    const titulo = d.createElement('span');
    titulo.textContent = nome;
    titulo.style.cssText = 'flex:1;overflow:hidden;text-overflow:ellipsis;white-space:nowrap';
    const guardar = d.createElement('a');
    guardar.href = url;
    guardar.download = nome;
    guardar.textContent = 'Guardar PDF';
    guardar.style.cssText = 'background:#0284c7;color:#fff;text-decoration:none;padding:6px 12px;border-radius:6px;font-weight:600';
    barra.append(titulo, guardar);
    const frame = d.createElement('iframe');
    frame.src = url;
    frame.title = nome;
    frame.style.cssText = 'flex:1;border:0;width:100%';
    d.body.append(barra, frame);
    return true;
  } catch {
    return false; // janela noutra origem ou bloqueada — abre o PDF direto
  }
}

const ehTatil = () => typeof window !== 'undefined' && window.matchMedia?.('(pointer: coarse)').matches;

/**
 * Imprime um PDF já descarregado (tem de ser chamado diretamente no clique, sem await antes).
 * Telemóvel: abre a partilha do sistema — escolhe-se a app da impressora (ex.: Marklife) ou guarda-se.
 * Computador: abre a janela de impressão do browser.
 */
export async function imprimirPdf(blob: Blob, nome: string): Promise<void> {
  const file = new File([blob], nome, { type: 'application/pdf' });
  if (ehTatil() && navigator.canShare?.({ files: [file] })) {
    try {
      await navigator.share({ files: [file], title: nome });
    } catch (err) {
      if ((err as DOMException)?.name !== 'AbortError') throw err; // cancelar a partilha não é erro
    }
    return;
  }
  const url = URL.createObjectURL(blob);
  if (ehTatil()) {
    // Telemóvel sem partilha de ficheiros (ex.: browser antigo): abre o PDF no visualizador.
    if (!window.open(url, '_blank')) descarregar(url, nome);
    setTimeout(() => URL.revokeObjectURL(url), 120_000);
    return;
  }
  const frame = document.createElement('iframe');
  frame.style.cssText = 'position:fixed;right:0;bottom:0;width:0;height:0;border:0';
  frame.src = url;
  frame.onload = () => {
    try {
      frame.contentWindow?.focus();
      frame.contentWindow?.print();
    } catch {
      window.open(url, '_blank');
    }
    setTimeout(() => { frame.remove(); URL.revokeObjectURL(url); }, 120_000);
  };
  document.body.appendChild(frame);
}

/** Guarda um blob já descarregado com o nome dado. */
export function guardarBlob(blob: Blob, nome: string) {
  const url = URL.createObjectURL(blob);
  descarregar(url, nome);
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}

/** Faz download autenticado de um endpoint que devolve um ficheiro (CSV/blob) com o nome sugerido. */
export async function downloadFile(path: string, fallbackName: string): Promise<void> {
  const resp = await api.get<Blob>(path, { responseType: 'blob' });
  // Tenta extrair filename do header Content-Disposition
  let filename = fallbackName;
  const cd = resp.headers?.['content-disposition'] as string | undefined;
  if (cd) {
    const m = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(cd);
    if (m) filename = decodeURIComponent(m[1]);
  }
  const url = URL.createObjectURL(resp.data);
  const a = document.createElement('a');
  a.href = url;
  a.download = filename;
  document.body.appendChild(a);
  a.click();
  document.body.removeChild(a);
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}
