import { useState } from 'react';
import { FormPage } from '../../editor/FormPage';
import type { Profile } from '../../model';

interface Props {
  title: string;
  label: string;
  backLabel: string;
  move: boolean;
  targets: Profile[];
  onBack(): void;
  onConfirm(targetId: string): Promise<void>;
}

export function TransferTargetPage({ title, label, backLabel, move, targets, onBack, onConfirm }: Props) {
  const [selected, setSelected] = useState(targets[0]?.id ?? '');

  return (
    <FormPage
      id="transfer-target"
      title={title}
      backLabel={backLabel}
      confirm={move ? '确认转移' : '确认复制'}
      close={onBack}
      submit={async () => {
        if (!selected) throw new Error('请选择目标环境。');
        await onConfirm(selected);
      }}
    >
      <section className="editor-section">
        <h2>{label}</h2>
        {targets.length === 0 ? (
          <p className="muted">暂无其他可用目标环境。</p>
        ) : (
          <div className="data-list">
            {targets.map((target) => (
              <label className="data-row data-row-btn transfer-target-row" key={target.id}>
                <input
                  type="radio"
                  name="transfer-target"
                  value={target.id}
                  checked={selected === target.id}
                  onChange={() => setSelected(target.id)}
                />
                <div className="data-main">
                  <div className="data-title">
                    <span>{target.name}</span>
                  </div>
                  <p className="data-sub mono">{target.root}</p>
                </div>
              </label>
            ))}
          </div>
        )}
      </section>
    </FormPage>
  );
}
