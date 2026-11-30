import { createContext, useContext, useRef, useState, type ReactNode } from 'react';

interface Operations {
  busy: string | null;
  execute<T>(name: string, work: () => Promise<T>, queueSame?: boolean): Promise<T>;
}

const Context = createContext<Operations | null>(null);

export function OperationProvider({ children }: { children: ReactNode }) {
  const [busy, setBusy] = useState<string | null>(null);
  const active = useRef<Set<Promise<unknown>>>(new Set());

  async function execute<T>(name: string, work: () => Promise<T>, _queueSame = false): Promise<T> {
    const task = Promise.resolve().then(work);
    active.current.add(task);
    setBusy(name);
    try { return await task; }
    finally {
      active.current.delete(task);
      if (active.current.size === 0) setBusy(null);
    }
  }

  return <Context.Provider value={{ busy, execute }}>{children}</Context.Provider>;
}

export function useOperations(): Operations {
  const operations = useContext(Context);
  if (!operations) throw new Error('OperationProvider is missing.');
  return operations;
}
