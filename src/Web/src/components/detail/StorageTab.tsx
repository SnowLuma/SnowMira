import type { Profile } from '../../model';
import { TabHeader } from './TabHeader';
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
      <TabHeader
        stats={[
          { label: '总占用', value: storage ? formatBytes(storage.totalBytes) : loading ? '计算中…' : '—' },
          { label: '配置与会话', value: storage ? formatBytes(storage.homeBytes) : '—' },
          { label: '客户端数据', value: storage ? formatBytes(storage.desktopBytes) : '—' },
          { label: '工作目录', value: storage ? formatBytes(storage.workspaceBytes) : '—' }
        ]}
        loading={loading}
        disabled={!p.exists}
        onRefresh={onRefresh}
      />
      {storage && storage.totalBytes > 0 && (
        <div className="tab-bar-wrap">
          <div className="seg-bar" aria-hidden="true">
            <i className="seg-a" style={{ width: `${(storage.homeBytes / storage.totalBytes) * 100}%` }} />
            <i className="seg-b" style={{ width: `${(storage.desktopBytes / storage.totalBytes) * 100}%` }} />
            <i className="seg-c" style={{ width: `${(storage.workspaceBytes / storage.totalBytes) * 100}%` }} />
          </div>
          <div className="visual-legend">
            <span><em className="seg-a" />配置与会话</span>
            <span><em className="seg-b" />客户端数据</span>
            <span><em className="seg-c" />工作目录</span>
          </div>
        </div>
      )}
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
