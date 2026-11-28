import { useLayoutEffect, useRef } from 'react';
import { LineInput } from './LineInput';
import './DirectoryInput.css';

interface Props {
  id: string;
  name?: string;
  value: string;
  placeholder?: string;
  disabled?: boolean;
  onChange(value: string): void;
  onBrowse(): void;
}

export function DirectoryInput({ id, name, value, placeholder, disabled, onChange, onBrowse }: Props) {
  const input = useRef<HTMLInputElement>(null);
  useLayoutEffect(() => {
    const field = input.current;
    if (field && document.activeElement !== field) field.scrollLeft = field.scrollWidth;
  }, [value]);

  return <div className="directory-input line-field">
    <LineInput ref={input} id={id} name={name} type="text" value={value} title={value}
      placeholder={placeholder} disabled={disabled} required autoComplete="off" spellCheck={false}
      onChange={event => onChange(event.currentTarget.value)}/>
    <button type="button" disabled={disabled} onClick={onBrowse} aria-label="浏览目录" title="浏览目录">
      <span aria-hidden="true">&#xE8B7;</span>浏览
    </button>
  </div>;
}
