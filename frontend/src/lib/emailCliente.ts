// 21/12: mesma regra do servidor (RepairDesk.Core/Validation/EmailCliente.cs) — um cliente escreveu
// «nome@hotmail.combia te» e o botão Email não abria. Mostra-se o erro e a correção provável.
const FORMATO = /^[^@\s]+@[^@\s]+\.[A-Za-z]{2,}$/;
const DOMINIOS = [
  'gmail.com', 'hotmail.com', 'hotmail.pt', 'outlook.com', 'outlook.pt', 'live.com', 'live.com.pt', 'live.pt',
  'sapo.pt', 'yahoo.com', 'icloud.com', 'me.com', 'msn.com', 'netcabo.pt', 'clix.pt', 'iol.pt',
].sort((a, b) => b.length - a.length);

export function emailValido(email: string | null | undefined): boolean {
  return !!email && email.trim().length <= 160 && FORMATO.test(email.trim());
}

export function sugestaoEmail(email: string | null | undefined): string | null {
  if (!email) return null;
  const e = email.trim().toLowerCase();
  const at = e.indexOf('@');
  if (at <= 0) return null;
  const local = e.slice(0, at).replace(/\s/g, '');
  const dominio = e.slice(at + 1).replace(/\s/g, '');
  for (const d of DOMINIOS) if (dominio.startsWith(d) && dominio !== d) return `${local}@${d}`;
  const junto = `${local}@${dominio}`;
  return junto !== e && emailValido(junto) ? junto : null;
}
