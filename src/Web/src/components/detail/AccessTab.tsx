import { useEffect, useState } from 'react';
import { groupColor } from '../../directory/catalog';
import { ungrouped, type Group, type Profile } from '../../model';
import { SelectMenu } from '../DropdownMenu';
import { LineInput } from '../LineInput';

interface Props {
  profile: Profile;
  groups: Group[];
  busy: string | null;
  hidden: boolean;
  saveEnvironment(fields: Record<string, unknown>): Promise<unknown>;
}

export function AccessTab({ profile: p, groups, busy, hidden, saveEnvironment }: Props) {
  const [access, setAccess] = useState({
    name: p.name,
    groupId: p.groupId ?? '',
    mode: p.mode ?? 'api-key',
    endpoint: p.endpoint ?? '',
    model: p.model ?? '',
    apiKey: ''
  });

  useEffect(() => {
    setAccess({
      name: p.name,
      groupId: p.groupId ?? '',
      mode: p.mode ?? 'api-key',
      endpoint: p.endpoint ?? '',
      model: p.model ?? '',
      apiKey: ''
    });
  }, [p.id, p.name, p.groupId, p.mode, p.endpoint, p.model]);

  const setField = <K extends keyof typeof access>(key: K, value: (typeof access)[K]) =>
    setAccess((prev) => ({ ...prev, [key]: value }));

  return (
    <section className="access-panel" role="tabpanel" id="panel-access" aria-labelledby="tab-access" hidden={hidden}>
      <form
        className="access-form"
        onSubmit={async (e) => {
          e.preventDefault();
          if (await saveEnvironment({ ...access, groupId: access.groupId || null }) !== undefined)
            setField('apiKey', '');
        }}
      >
        <dl className="profile-fields access-fields">
          <div>
            <dt><label htmlFor="access-name">环境名称</label></dt>
            <dd>
              <LineInput
                id="access-name"
                value={access.name}
                disabled={!p.exists || !!busy}
                maxLength={60}
                required
                onChange={(e) => setField('name', e.currentTarget.value)}
              />
            </dd>
          </div>
          {groups.length > 0 && (
            <div>
              <dt>分组</dt>
              <dd>
                <SelectMenu
                  id="access-group"
                  label="分组"
                  value={access.groupId}
                  onChange={(v) => setField('groupId', v)}
                  options={[
                    { value: '', label: ungrouped.name, swatch: groupColor(ungrouped.id) },
                    ...groups.map((g) => ({ value: g.id, label: g.name, swatch: groupColor(g.id) }))
                  ]}
                />
              </dd>
            </div>
          )}
          <div>
            <dt>接入方式</dt>
            <dd className="mode-options" role="radiogroup" aria-label="接入方式">
              <label>
                <input
                  type="radio"
                  name="access-mode"
                  value="api-key"
                  disabled={!p.exists || !!busy}
                  checked={access.mode === 'api-key'}
                  onChange={() => setField('mode', 'api-key')}
                />
                <span>API Key</span>
              </label>
              <label>
                <input
                  type="radio"
                  name="access-mode"
                  value="oauth"
                  disabled={!p.exists || !!busy}
                  checked={access.mode === 'oauth'}
                  onChange={() => setField('mode', 'oauth')}
                />
                <span>官方 OAuth</span>
              </label>
            </dd>
          </div>
          {access.mode === 'api-key' && (
            <>
              <div>
                <dt><label htmlFor="access-endpoint">API 地址</label></dt>
                <dd>
                  <LineInput
                    id="access-endpoint"
                    value={access.endpoint}
                    disabled={!p.exists || !!busy}
                    placeholder="https://api.openai.com/v1"
                    maxLength={2048}
                    autoComplete="off"
                    onChange={(e) => setField('endpoint', e.currentTarget.value)}
                  />
                </dd>
              </div>
              <div>
                <dt><label htmlFor="access-key">API 密钥</label></dt>
                <dd>
                  <LineInput
                    id="access-key"
                    type="text"
                    value={access.apiKey}
                    disabled={!p.exists || !!busy}
                    placeholder={p.keyState === 'saved' ? '留空保持不变' : 'sk-...'}
                    autoComplete="off"
                    spellCheck={false}
                    autoCapitalize="none"
                    maxLength={8192}
                    onChange={(e) => setField('apiKey', e.currentTarget.value)}
                  />
                </dd>
              </div>
            </>
          )}
          <div>
            <dt><label htmlFor="access-model">模型 ID</label></dt>
            <dd>
              <LineInput
                id="access-model"
                value={access.model}
                disabled={!p.exists || !!busy}
                placeholder="可选"
                maxLength={160}
                autoComplete="off"
                onChange={(e) => setField('model', e.currentTarget.value)}
              />
            </dd>
          </div>
        </dl>
        <div className="access-submit">
          <button type="submit" className="button primary" disabled={!p.exists || !!busy}>
            保存环境设置
          </button>
        </div>
      </form>
    </section>
  );
}
