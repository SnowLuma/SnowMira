import type { Running } from './model';

type EventData = { type: 'window-state'; maximized: boolean; backdropAvailable: boolean } | { type: 'running'; running: Running }
  | { type: 'update-progress'; percent: number }
  | { type: 'protocol'; id?: string; message?: string; error?: string };
type Reply = { requestId: string; ok: boolean; result?: unknown; error?: string };
interface WebView {
  postMessage(message: object): void;
  postMessageWithAdditionalObjects(message: object, additionalObjects: File[]): void;
  addEventListener(name: 'message', listener: (event: MessageEvent<EventData | Reply>) => void): void;
}
declare global { interface Window { chrome?: { webview?: WebView } } }
const channel = window.chrome?.webview;
let serial = 0;
const pending = new Map<string, (reply: Reply) => void>();
const listeners = new Set<(data: EventData) => void>();
channel?.addEventListener('message', ({ data }) => {
  if ('type' in data) listeners.forEach(listener => listener(data));
  else {
    pending.get(data.requestId)?.(data);
    pending.delete(data.requestId);
  }
});
export function subscribe(listener: (data: EventData) => void) {
  listeners.add(listener);
  return () => { listeners.delete(listener); };
}
export function windowAction(action: string, fields: object = {}) { channel?.postMessage({ action, ...fields }); }
export function pickDirectory(path: string) { return send<string | null>('pick-directory', { path }); }
export function send<T>(action: string, fields: object = {}, files?: File[]): Promise<T> {
  if (!channel) return Promise.reject(new Error('请通过 Windows 程序打开此界面。'));
  const requestId = String(++serial);
  return new Promise((resolve, reject) => {
    pending.set(requestId, reply => reply.ok ? resolve(reply.result as T) : reject(new Error(reply.error)));
    try {
      const message = { requestId, action, ...fields };
      if (files) channel.postMessageWithAdditionalObjects(message, files);
      else channel.postMessage(message);
    }
    catch (error) { pending.delete(requestId); reject(error); }
  });
}
