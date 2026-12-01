import { createContext, useContext, useRef, useState, type ReactNode } from 'react';

interface Operations {
  busy: string | null;
  execute<T>(name: string, work: () => Promise<T>): Promise<T>;
}

const Context = createContext<Operations | null>(null);

export function OperationProvider({ children }: { children: ReactNode }) {
  const [busy, setBusy] = useState<string | null>(null);
  const active = useRef<Map<Promise<unknown>, string>>(new Map());

  async function execute<T>(name: string, work: () => Promise<T>): Promise<T> {
    const task = Promise.resolve().then(work);
    active.current.set(task, name);
    setBusy(name);
    try { return await task; }
    finally {
      active.current.delete(task);
      const next = Array.from(active.current.values()).at(-1) ?? null;
      setBusy(next);
    }
  }

  return <Context.Provider value={{ busy, execute }}>{children}</Context.Provider>;
}

export function useOperations(): Operations {
  const operations = useContext(Context);
  if (!operations) throw new Error('OperationProvider is missing.');
  return operations;
}
