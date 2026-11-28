import { useState, type ReactNode } from 'react';
import { useOperations } from '../operations';

interface Props {
  id: string;
  title: string;
  backLabel: string;
  confirm: string;
  close(): void;
  submit(form: FormData): Promise<void>;
  children: ReactNode | ((state: { error: string; perform(work: () => Promise<void>): Promise<void> }) => ReactNode);
  danger?: boolean;
  submitId?: string;
}

export function FormPage({ id, title, backLabel, confirm, close, submit, children, danger, submitId }: Props) {
  const { busy, execute } = useOperations();
  const [error, setError] = useState('');
  async function perform(work: () => Promise<void>) {
    setError('');
    try { await execute('edit', work); }
    catch (err) { setError((err as Error).message); }
  }

  return <article className="form-page" id={id + '-page'} aria-labelledby={id + '-title'}>
    <form id={id + '-form'} onChange={() => { if (error) setError(''); }} onSubmit={event => {
      event.preventDefault();
      const fields = new FormData(event.currentTarget);
      void perform(() => submit(fields));
    }}>
      <header className="form-header">
        <button type="button" className="back-link" data-back disabled={!!busy} onClick={close}><i aria-hidden="true"/>{backLabel}</button>
        <div className="form-title">
          <h1 id={id + '-title'}>{title}</h1>
          <button type="submit" id={submitId} className={'button ' + (danger ? 'danger' : 'primary')} disabled={!!busy}>{confirm}</button>
        </div>
        <p id={id + '-error'} className="form-error" role="alert" hidden={!error}>{error}</p>
      </header>
      <div className="form-scroll" data-scroll><div className="form-fields">
        {typeof children === 'function' ? children({ error, perform }) : children}
      </div></div>
    </form>
  </article>;
}
