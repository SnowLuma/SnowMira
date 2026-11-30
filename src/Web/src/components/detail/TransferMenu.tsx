import { useEffect } from 'react';

export interface TransferMenuState<T> {
  x: number;
  y: number;
  label: string;
  payload: T;
}

interface Props<T> {
  menu: TransferMenuState<T> | null;
  onClose(): void;
  onChoose(move: boolean, payload: T): void;
}

export function TransferMenu<T>({ menu, onClose, onChoose }: Props<T>) {
  useEffect(() => {
    if (!menu) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
    };
    const onClick = () => onClose();
    window.addEventListener('keydown', onKey);
    window.addEventListener('mousedown', onClick);
    return () => {
      window.removeEventListener('keydown', onKey);
      window.removeEventListener('mousedown', onClick);
    };
  }, [menu, onClose]);

  if (!menu) return null;

  const left = Math.min(menu.x, window.innerWidth - 160);
  const top = Math.min(menu.y, window.innerHeight - 96);

  return (
    <div
      className="transfer-menu"
      style={{ left: Math.max(8, left), top: Math.max(8, top) }}
      role="menu"
      onMouseDown={(e) => e.stopPropagation()}
    >
      <button
        type="button"
        role="menuitem"
        onClick={() => {
          onClose();
          onChoose(false, menu.payload);
        }}
      >
        复制到…
      </button>
      <button
        type="button"
        role="menuitem"
        onClick={() => {
          onClose();
          onChoose(true, menu.payload);
        }}
      >
        转移到…
      </button>
    </div>
  );
}
