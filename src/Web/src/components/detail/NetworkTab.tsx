import type { Profile } from '../../model';
import type { ProfileAction } from './types';

interface Props {
  profile: Profile;
  busy: string | null;
  hidden: boolean;
  action(action: ProfileAction): void;
}

export function NetworkTab({ profile: p, busy, hidden, action }: Props) {
  return (
    <section className="network-panel" role="tabpanel" id="panel-network" aria-labelledby="tab-network" hidden={hidden}>
      <dl className="profile-fields network-fields">
        <div>
          <dt>环境代理</dt>
          <dd className="network-row">
            <span className="mono">{p.proxy || '未设置'}</span>
            <span className="shortcut-actions">
              <button type="button" id="edit-proxy" className="button small" disabled={!p.exists || !!busy} onClick={() => action('proxy')}>
                编辑代理
              </button>
            </span>
          </dd>
        </div>
      </dl>
    </section>
  );
}
