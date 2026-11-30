import { useEffect, useRef, useState, type PointerEvent as ReactPointerEvent } from 'react';
import type { Position } from './catalog';

export type Payload = { kind: 'rows' | 'group'; ids: string[]; label: string };
export type Destination = Position & { newGroup?: boolean; trash?: boolean; peek?: boolean; key: string };
interface Drag {
  payload: Payload;
  x: number;
  y: number;
  target: Destination | null;
}
function locate(x: number, y: number, p: Payload): Destination | null {
  const el = document.elementFromPoint(x, y);
  if (!el) return null;
  if (p.kind === 'rows' && el.closest('[data-trash-drop]')) return { group: '', trash: true, key: 'trash' };
  if (p.kind === 'rows' && el.closest('[data-new-drop]')) return { group: '', newGroup: true, key: 'new' };
  if (p.kind === 'rows') {
    const r = el.closest<HTMLElement>('[data-row],[data-anchor-row]');
    if (r) {
      const row = (r.dataset.row || r.dataset.anchorRow)!,
        group = r.dataset.gid!;
      if (p.ids.includes(row)) return null;
      const box = r.getBoundingClientRect(),
        after = y >= box.top + box.height / 2;
      return { group, row, after, key: row + (after ? 'b' : 'a') };
    }
  }
  const g = el.closest<HTMLElement>(p.kind === 'rows' ? '[data-dest]' : '[data-gsort]');
  if (!g) return null;
  const group = (p.kind === 'rows' ? g.dataset.dest : g.dataset.gsort)!;
  if (p.kind === 'group' && p.ids[0] === group) return null;
  const rect = g.getBoundingClientRect();
  const after = y > rect.top + rect.height / 2;
  const peek = g.hasAttribute('data-dock');
  return {
    group,
    after,
    peek,
    key: 'g' + group + (peek ? 'p' : '') + (p.kind === 'rows' ? '' : after ? 'b' : 'a')
  };
}
function scrollAxis(el: HTMLElement, delta: number, prop: 'scrollTop' | 'scrollLeft') {
  if (!delta) return false;
  const old = el[prop];
  el[prop] += delta;
  return el[prop] !== old;
}
function scrollAt(x: number, y: number) {
  let el: HTMLElement | null = document.elementFromPoint(x, y) as HTMLElement | null;
  let vertical = false,
    horizontal = false;
  while (el && el !== document.body) {
    if (el.hasAttribute('data-scroll')) {
      const r = el.getBoundingClientRect();
      const step = (p: number, a: number, b: number) =>
        p - a < 28 ? -Math.ceil((28 - p + a) * 0.43) : b - p < 28 ? Math.ceil((28 - b + p) * 0.43) : 0;
      vertical ||= scrollAxis(el, step(y, r.top, r.bottom), 'scrollTop');
      horizontal ||= scrollAxis(el, step(x, r.left, r.right), 'scrollLeft');
    }
    el = el.parentElement;
  }
}
export function useDrag(onDrop: (p: Payload, target: Destination) => void, onStart?: (p: Payload) => void) {
  const [drag, setDrag] = useState<Drag | null>(null);
  const pending = useRef<{ x: number; y: number; p: Payload; pid: number } | null>(null);
  const current = useRef<Drag | null>(null),
    suppress = useRef(false);
  const callbacks = useRef({ onDrop, onStart });
  callbacks.current = { onDrop, onStart };
  useEffect(() => {
    let frame = 0;
    let lastDraw: Drag | null = null;
    function draw() {
      const d = current.current;
      if (!d) return;
      scrollAt(d.x, d.y);
      d.target = locate(d.x, d.y, d.payload);
      if (!lastDraw || d.x !== lastDraw.x || d.y !== lastDraw.y || d.target?.key !== lastDraw.target?.key) {
        lastDraw = { ...d };
        setDrag(lastDraw);
      }
      frame = requestAnimationFrame(draw);
    }
    function slide(e: PointerEvent) {
      const start = pending.current;
      if (!start || e.pointerId !== start.pid) return;
      if (!current.current) {
        if (Math.hypot(e.clientX - start.x, e.clientY - start.y) < 5) return;
        callbacks.current.onStart?.(start.p);
        current.current = { payload: start.p, x: e.clientX, y: e.clientY, target: null };
        document.body.classList.add('dragging');
        suppress.current = true;
        frame = requestAnimationFrame(draw);
      }
      current.current.x = e.clientX;
      current.current.y = e.clientY;
      e.preventDefault();
    }
    function stop() {
      pending.current = null;
      current.current = null;
      lastDraw = null;
      cancelAnimationFrame(frame);
      setDrag(null);
      document.body.classList.remove('dragging');
      window.setTimeout(() => {
        suppress.current = false;
      }, 0);
    }
    function finish(e: PointerEvent) {
      if (e.pointerId !== pending.current?.pid) return;
      const d = current.current;
      const target = d && locate(e.clientX, e.clientY, d.payload);
      stop();
      if (d && target) callbacks.current.onDrop(d.payload, target);
    }
    function escape(e: KeyboardEvent) {
      if (e.key === 'Escape' && pending.current) {
        e.preventDefault();
        stop();
      }
    }
    function click(e: MouseEvent) {
      if (suppress.current) {
        e.preventDefault();
        e.stopImmediatePropagation();
      }
    }
    window.addEventListener('pointermove', slide, { passive: false });
    window.addEventListener('pointerup', finish);
    window.addEventListener('pointercancel', stop);
    window.addEventListener('blur', stop);
    window.addEventListener('keydown', escape, true);
    window.addEventListener('click', click, true);
    return () => {
      cancelAnimationFrame(frame);
      document.body.classList.remove('dragging');
      window.removeEventListener('pointermove', slide);
      window.removeEventListener('pointerup', finish);
      window.removeEventListener('pointercancel', stop);
      window.removeEventListener('blur', stop);
      window.removeEventListener('keydown', escape, true);
      window.removeEventListener('click', click, true);
    };
  }, []);
  function begin(e: ReactPointerEvent, p: Payload) {
    if (e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || !e.isPrimary) return;
    pending.current = { x: e.clientX, y: e.clientY, p, pid: e.pointerId };
  }
  return { drag, begin };
}
