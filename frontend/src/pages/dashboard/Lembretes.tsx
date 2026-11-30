import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Circle, ListTodo, Plus } from 'lucide-react';
import { SectionCard } from '../../components/ui';
import { toast } from '../../lib/toast';
import { apiErrorMessage } from '../../lib/errors';
import { formatDateOnly } from '../../lib/money';
import { internalTasksApi } from '../../lib/internalTasks/api';
import { InternalTaskStatus, TarefaFoco, type InternalTask } from '../../lib/internalTasks/types';

const MAX_VISIVEIS = 8;

/** Ordem: atrasados, Hoje, Semana, sem foco, Ideias; dentro de cada grupo, os mais antigos primeiro. */
const ORDEM_FOCO: Record<TarefaFoco, number> = { 1: 0, 2: 1, 0: 2, 3: 3 };
const atrasado = (t: InternalTask) => !!t.dueAt && new Date(t.dueAt).getTime() < Date.now();
function ordenar(a: InternalTask, b: InternalTask) {
  const la = atrasado(a) ? -1 : ORDEM_FOCO[a.foco];
  const lb = atrasado(b) ? -1 : ORDEM_FOCO[b.foco];
  return la - lb || a.createdAt.localeCompare(b.createdAt);
}

/**
 * 30/11: lista de lembretes no Dashboard («PS3 — trocar entrada USB», «Pôr o fogão à venda»).
 * São as mesmas tarefas internas da página Tarefas (uma só fonte de verdade): escrever e Enter cria
 * uma tarefa sem foco (não conta para o limite de 3 do «Hoje»); o círculo marca-a como feita.
 */
export function Lembretes() {
  const qc = useQueryClient();
  const [texto, setTexto] = useState('');
  const lista = useQuery({
    queryKey: ['internal-tasks', 'pendentes'],
    queryFn: () => internalTasksApi.list({ status: InternalTaskStatus.Pendente }),
  });
  const pendentes = [...(lista.data ?? [])].sort(ordenar);
  const visiveis = pendentes.slice(0, MAX_VISIVEIS);
  const invalidar = () => qc.invalidateQueries({ queryKey: ['internal-tasks'] });

  const criar = useMutation({
    mutationFn: (title: string) => internalTasksApi.create({ title, foco: TarefaFoco.Nenhum }),
    onSuccess: () => { setTexto(''); invalidar(); },
    onError: (err) => toast.error('Não gravou o lembrete', apiErrorMessage(err)),
  });

  const concluir = useMutation({
    mutationFn: (t: InternalTask) => internalTasksApi.changeStatus(t.id, InternalTaskStatus.Concluida),
    onSuccess: (_, t) => {
      invalidar();
      toast.successWithAction(`Feito: ${t.title}`, {
        label: 'Anular',
        onClick: () => void internalTasksApi.changeStatus(t.id, InternalTaskStatus.Pendente).then(invalidar),
      });
    },
    onError: (err) => toast.error('Não mudou', apiErrorMessage(err)),
  });

  return (
    <SectionCard
      title={
        <span className="flex items-center gap-2 text-sm font-semibold">
          <ListTodo size={15} className="text-brand-600" /> Lembretes
          {pendentes.length > 0 && <span className="rounded-full bg-zinc-100 px-2 text-xs font-medium tabular-nums text-zinc-600 dark:bg-zinc-800 dark:text-zinc-300">{pendentes.length}</span>}
        </span>
      }
      action={<Link to="/tarefas" className="text-sm text-brand-700 hover:underline dark:text-brand-300">Ver todos</Link>}
      bodyClassName="p-0"
    >
      <form
        className="flex items-center gap-2 border-b border-zinc-100 px-4 py-2 dark:border-zinc-800"
        onSubmit={(e) => {
          e.preventDefault();
          const t = texto.trim();
          if (t.length >= 2 && !criar.isPending) criar.mutate(t);
        }}
      >
        <Plus size={15} className="shrink-0 text-zinc-400" aria-hidden />
        <input
          value={texto}
          onChange={(e) => setTexto(e.target.value)}
          placeholder="Novo lembrete… (ex.: PS3 — trocar entrada USB) e Enter"
          aria-label="Novo lembrete"
          maxLength={200}
          className="min-h-9 w-full bg-transparent text-sm outline-none placeholder:text-zinc-400"
        />
      </form>
      {lista.isLoading ? (
        <p className="px-4 py-3 text-sm text-zinc-400">A carregar…</p>
      ) : lista.isError ? (
        <p className="px-4 py-3 text-sm text-rose-600">{apiErrorMessage(lista.error)}</p>
      ) : visiveis.length === 0 ? (
        <p className="px-4 py-3 text-sm text-zinc-500">Sem lembretes. Escreve acima o que não podes esquecer.</p>
      ) : (
        <ul className="divide-y divide-zinc-100 dark:divide-zinc-800">
          {visiveis.map((t) => {
            const late = atrasado(t);
            return (
              <li key={t.id} className="flex min-h-11 items-center gap-3 px-4 py-1.5 text-sm">
                <button
                  type="button"
                  onClick={() => concluir.mutate(t)}
                  disabled={concluir.isPending}
                  aria-label={`Marcar como feito: ${t.title}`}
                  title="Marcar como feito"
                  className="grid h-8 w-8 shrink-0 place-items-center rounded-full text-zinc-400 transition hover:bg-emerald-50 hover:text-emerald-600 dark:hover:bg-emerald-950/40"
                >
                  <Circle size={18} />
                </button>
                <span className="min-w-0 flex-1">
                  <span className="block truncate">{t.title}</span>
                  {(t.dueAt || t.foco === TarefaFoco.Hoje || t.vendaNumero) && (
                    <span className="block truncate text-xs text-zinc-500">
                      {t.foco === TarefaFoco.Hoje && <span className="font-medium text-rose-600 dark:text-rose-400">Hoje</span>}
                      {t.dueAt && (
                        <span className={late ? 'font-medium text-rose-600 dark:text-rose-400' : ''}>
                          {t.foco === TarefaFoco.Hoje ? ' · ' : ''}{late ? 'atrasado desde' : 'até'} {formatDateOnly(t.dueAt)}
                        </span>
                      )}
                      {t.vendaNumero && <> · venda #{t.vendaNumero}</>}
                    </span>
                  )}
                </span>
              </li>
            );
          })}
        </ul>
      )}
      {pendentes.length > MAX_VISIVEIS && (
        <Link to="/tarefas" className="block border-t border-zinc-100 px-4 py-2 text-xs text-brand-700 hover:underline dark:border-zinc-800 dark:text-brand-300">
          + {pendentes.length - MAX_VISIVEIS} lembrete(s)
        </Link>
      )}
    </SectionCard>
  );
}
