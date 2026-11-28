import { createContext, useContext, useRef, useState, type ReactNode } from 'react';

interface Operations {
  busy: string | null;
  execute<T>(name: string, work: () => Promise<T>, queueSame?: boolean): Promise<T>;
}

const Context = createContext<Operations | null>(null);

export function OperationProvider({ children }: { children: ReactNode }) {
  const [busy, setBusy] = useState<string | null>(null);
  const active = useRef<{ name: string; task: Promise<unknown> } | null>(null);

  async function execute<T>(name: string, work: () => Promise<T>, queueSame = false): Promise<T> {
    const previous = active.current;
    if (previous && !(queueSame && previous.name === name))
      throw new Error('上一项操作正在处理，请稍后重试。');
    // Each slider commit still runs if the preceding preference write fails.
    const task = previous ? previous.task.then(work, work) : Promise.resolve().then(work);
    active.current = { name, task };
    setBusy(name);
    try { return await task; }
    finally {
      if (active.current?.task === task) {
        active.current = null;
        setBusy(null);
      }
    }
  }

  return <Context.Provider value={{ busy, execute }}>{children}</Context.Provider>;
}

export function useOperations(): Operations {
  const operations = useContext(Context);
  if (!operations) throw new Error('OperationProvider is missing.');
  return operations;
}
