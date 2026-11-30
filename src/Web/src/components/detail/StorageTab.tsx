import type { Profile } from '../../model';
import { formatBytes, type ProfileAction, type StorageData } from './types';

interface Props {
  profile: Profile;
  storage: StorageData | null;
  loading: boolean;
  error: string | null;
  hidden: boolean;
  onRefresh(): void;
  action(action: ProfileAction): void;
  open(folder: string): void;
}

const folders = [
  ['home', '配置与会话'],
  ['desktop', '客户端数据'],
  ['workspace', '工作目录']
] as const;

const files = [
  { id: 'config', action: 'toml', name: 'config.toml' },
  { id: 'edit-env', action: 'env', name: '.env' }
] as const;

export function StorageTab({ profile: p, storage, loading, error, hidden, onRefresh, action, open }: Props) {
  return (
    <section className="storage-panel" role="tabpanel" id="panel-storage" aria-labelledby="tab-storage" hidden={hidden}>
      <div className="tab-header">
        <div className="tab-stats">
          <div className="stat-card">
            <span>总占用</span>
            <strong>{storage ? formatBytes(storage.totalBytes) : loading ? '计算中…' : '—'}</strong>
          </div>
          <div className="stat-card">
            <span>配置与会话</span>
            <strong>{storage ? formatBytes(storage.homeBytes) : '—'}</strong>
          </div>
          <div className="stat-card">
            <span>客户端数据</span>
            <strong>{storage ? formatBytes(storage.desktopBytes) : '—'}</strong>
          </div>
          <div className="stat-card">
            <span>工作目录</span>
            <strong>{storage ? formatBytes(storage.workspaceBytes) : '—'}</strong>
          </div>
        </div>
        <button type="button" className="button small" disabled={loading || !p.exists} onClick={onRefresh}>
          刷新
        </button>
      </div>
      {error && <p className="tab-note">{error}</p>}
      <div className="files-panel">
        <section>
          <h2>空间分布</h2>
          <div className="resource-list">
            {storage?.breakdown.map((item) => (
              <div className="storage-row" key={item.id}>
                <span>{item.label}</span>
                <span className="mono">{formatBytes(item.bytes)}</span>
              </div>
            ))}
            {files.map((file) => (
              <button
                key={file.id}
                id={file.id}
                disabled={!p.exists}
                title={'编辑 ' + file.name}
                onClick={() => action(file.action)}
              >
                {file.name}
              </button>
            ))}
          </div>
        </section>
        <section>
          <h2>目录</h2>
          <div className="resource-list">
            {folders.map(([id, label]) => (
              <button data-folder={id} key={id} disabled={!p.exists} title={p.paths[id]} onClick={() => open(id)}>
                {label}
              </button>
            ))}
            <button
              className="root-link"
              data-folder="root"
              title={p.root}
              disabled={!p.exists}
              onClick={() => open('root')}
            >
              打开根目录
            </button>
          </div>
        </section>
      </div>
    </section>
  );
}
