import type { InputHTMLAttributes, Ref, TextareaHTMLAttributes } from 'react';
import './LineInput.css';

const cx = (...names: Array<string | false | undefined>) => names.filter(Boolean).join(' ');

export function LineInput({
  className,
  ref,
  ...props
}: InputHTMLAttributes<HTMLInputElement> & { ref?: Ref<HTMLInputElement> }) {
  return <input ref={ref} {...props} className={cx('line-input', className)} />;
}

export function LineTextarea({
  className,
  ...props
}: TextareaHTMLAttributes<HTMLTextAreaElement>) {
  return <textarea {...props} className={cx('line-input', className)} />;
}
