import { useEffect, useRef, type FocusEvent, type KeyboardEvent, type ReactNode } from 'react';

interface Props {
  id?: string;
  className?: string;
  panelClassName?: string;
  panelRole?: string;
  panelLabel?: string;
  title?: string;
  ariaLabel?: string;
  disabled?: boolean;
  trigger: ReactNode;
  children(close: (restoreFocus?: boolean) => void): ReactNode;
}

const cx = (...names: Array<string | false | undefined>) => names.filter(Boolean).join(' ');

export function DropdownMenu({
  id,
  className,
  panelClassName,
  panelRole,
  panelLabel,
  title,
  ariaLabel,
  disabled,
  trigger,
  children
}: Props) {
  const ref = useRef<HTMLDetailsElement>(null);

  useEffect(() => {
    function outside(e: PointerEvent) {
      if (ref.current?.open && !ref.current.contains(e.target as Node)) {
        ref.current.open = false;
      }
    }
    document.addEventListener('pointerdown', outside);
    return () => document.removeEventListener('pointerdown', outside);
  }, []);

  function close(restoreFocus = false) {
    if (!ref.current) return;
    ref.current.open = false;
    if (restoreFocus) ref.current.querySelector('summary')?.focus();
  }

  function onKeyDown(e: KeyboardEvent<HTMLDetailsElement>) {
    if (e.key === 'Escape' && ref.current?.open) {
      e.stopPropagation();
      e.preventDefault();
      close(true);
    }
  }

  function onBlur(e: FocusEvent<HTMLDetailsElement>) {
    if (e.relatedTarget && !e.currentTarget.contains(e.relatedTarget as Node)) {
      e.currentTarget.open = false;
    }
  }

  return (
    <details
      id={id}
      ref={ref}
      className={cx('dropdown', className)}
      aria-disabled={disabled || undefined}
      onKeyDown={onKeyDown}
      onBlur={onBlur}
    >
      <summary
        title={title}
        aria-label={ariaLabel}
        tabIndex={disabled ? -1 : 0}
        onClick={(e) => {
          if (disabled) e.preventDefault();
        }}
      >
        {trigger}
      </summary>
      <div className={cx('dropdown-panel', panelClassName)} role={panelRole} aria-label={panelLabel}>
        {children(close)}
      </div>
    </details>
  );
}

export interface SelectOption {
  value: string;
  label: string;
  swatch?: string;
}

interface SelectMenuProps {
  id?: string;
  name?: string;
  value: string;
  options: SelectOption[];
  label?: string;
  onChange(value: string): void;
}

export function SelectMenu({ id, name, value, options, label, onChange }: SelectMenuProps) {
  const current = options.find((o) => o.value === value) ?? options[0];
  return (
    <div className="select-menu-wrap">
      {name && <input type="hidden" name={name} value={current?.value ?? ''} />}
      <DropdownMenu
        id={id}
        className="select-menu"
        panelClassName="select-menu-panel"
        panelRole="listbox"
        panelLabel={label}
        ariaLabel={label ? `${label}：${current?.label ?? ''}` : undefined}
        trigger={
          <>
            {current?.swatch && <i className="group-swatch" style={{ background: current.swatch }} aria-hidden="true" />}
            <span>{current?.label ?? ''}</span>
            <i className="chevron" aria-hidden="true" />
          </>
        }
      >
        {(close) =>
          options.map((opt) => (
            <button
              key={opt.value}
              type="button"
              role="option"
              aria-selected={opt.value === current?.value}
              className={opt.value === current?.value ? 'is-current' : undefined}
              title={opt.label}
              onClick={() => {
                close(true);
                if (opt.value !== current?.value) onChange(opt.value);
              }}
            >
              {opt.swatch && <i className="group-swatch" style={{ background: opt.swatch }} aria-hidden="true" />}
              <span>{opt.label}</span>
            </button>
          ))
        }
      </DropdownMenu>
    </div>
  );
}
