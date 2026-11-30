import { useEffect, useRef, useState, type PointerEvent as ReactPointerEvent, type WheelEvent as ReactWheelEvent } from 'react';

export type CropShape = 'circle' | 'square';
export type OutputSize = 32 | 64 | 128 | 256;

interface Props {
  sourceUrl: string;
  sourceWidth: number;
  sourceHeight: number;
  backLabel: string;
  onCancel: () => void;
  onConfirm: (pngDataUrl: string, size: OutputSize) => void;
}

interface TransformState {
  shape: CropShape;
  radiusPct: number;
  outputSize: OutputSize;
  zoom: number;
  offsetX: number;
  offsetY: number;
  rotation: number;
  flipX: boolean;
  flipY: boolean;
  bgMode: 'transparent' | 'color';
  bgColor: string;
}

const OUTPUT_SIZES: OutputSize[] = [32, 64, 128, 256];
const CANVAS_BOX = 260;

function initialZoom(w: number, h: number) {
  if (!w || !h) return 1;
  return CANVAS_BOX / Math.min(w, h);
}

function traceClipPath(ctx: CanvasRenderingContext2D, size: number, shape: CropShape, radiusPct: number) {
  ctx.beginPath();
  if (shape === 'circle') {
    ctx.arc(size / 2, size / 2, size / 2, 0, Math.PI * 2);
  } else {
    const r = Math.min(size / 2, (size * radiusPct) / 100);
    if (r <= 0) ctx.rect(0, 0, size, size);
    else ctx.roundRect(0, 0, size, size, r);
  }
  ctx.closePath();
}

function drawTransformedImage(
  ctx: CanvasRenderingContext2D,
  src: CanvasImageSource,
  srcW: number,
  srcH: number,
  displayW: number,
  targetSize: number,
  state: TransformState
) {
  const ratio = targetSize / CANVAS_BOX;
  const imgScale = displayW / srcW;
  ctx.save();
  ctx.translate(targetSize / 2 + state.offsetX * ratio, targetSize / 2 + state.offsetY * ratio);
  ctx.rotate((state.rotation * Math.PI) / 180);
  ctx.scale((state.flipX ? -1 : 1) * state.zoom * ratio * imgScale, (state.flipY ? -1 : 1) * state.zoom * ratio * imgScale);
  ctx.imageSmoothingEnabled = true;
  ctx.imageSmoothingQuality = 'high';
  ctx.drawImage(src, -srcW / 2, -srcH / 2);
  ctx.restore();
}

function buildPreviewCanvas(img: HTMLImageElement): HTMLCanvasElement {
  const maxSide = 640;
  const w = img.naturalWidth || 256;
  const h = img.naturalHeight || 256;
  const scale = Math.min(1, maxSide / Math.max(w, h));
  const canvas = document.createElement('canvas');
  canvas.width = Math.max(1, Math.round(w * scale));
  canvas.height = Math.max(1, Math.round(h * scale));
  const ctx = canvas.getContext('2d');
  if (ctx) {
    ctx.imageSmoothingEnabled = true;
    ctx.imageSmoothingQuality = 'high';
    ctx.drawImage(img, 0, 0, canvas.width, canvas.height);
  }
  return canvas;
}

function drawCheckerboard(ctx: CanvasRenderingContext2D, size: number) {
  const cell = 10;
  for (let y = 0; y < size; y += cell) {
    for (let x = 0; x < size; x += cell) {
      ctx.fillStyle = ((x / cell + y / cell) & 1) === 0 ? '#eef2f3' : '#dce4e7';
      ctx.fillRect(x, y, cell, cell);
    }
  }
}

export function IconEditorPage({ sourceUrl, sourceWidth, sourceHeight, backLabel, onCancel, onConfirm }: Props) {
  const baseZoom = initialZoom(sourceWidth, sourceHeight);
  const [state, setState] = useState<TransformState>({
    shape: 'circle',
    radiusPct: 0,
    outputSize: 128,
    zoom: baseZoom,
    offsetX: 0,
    offsetY: 0,
    rotation: 0,
    flipX: false,
    flipY: false,
    bgMode: 'transparent',
    bgColor: '#ffffff'
  });

  const imgRef = useRef<HTMLImageElement | null>(null);
  const previewSrcRef = useRef<HTMLCanvasElement | null>(null);
  const [loaded, setLoaded] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const mainCanvasRef = useRef<HTMLCanvasElement>(null);
  const preview64Ref = useRef<HTMLCanvasElement>(null);
  const preview32Ref = useRef<HTMLCanvasElement>(null);
  const dragRef = useRef<{ pid: number; startX: number; startY: number; origX: number; origY: number } | null>(null);
  const rafRef = useRef<number>(0);
  const pendingOffsetRef = useRef<{ x: number; y: number } | null>(null);

  useEffect(() => {
    setLoaded(false);
    setLoadError(null);
    const img = new Image();
    img.onload = () => {
      imgRef.current = img;
      previewSrcRef.current = buildPreviewCanvas(img);
      setLoaded(true);
    };
    img.onerror = () => {
      imgRef.current = null;
      previewSrcRef.current = null;
      setLoadError('无法在画布中加载该图片。');
    };
    img.src = sourceUrl;
    return () => {
      if (rafRef.current) cancelAnimationFrame(rafRef.current);
    };
  }, [sourceUrl]);

  useEffect(() => {
    const canvas = mainCanvasRef.current;
    const ctx = canvas?.getContext('2d');
    if (!canvas || !ctx) return;

    ctx.clearRect(0, 0, CANVAS_BOX, CANVAS_BOX);
    drawCheckerboard(ctx, CANVAS_BOX);

    const img = imgRef.current;
    const src = previewSrcRef.current;
    if (!loaded || !img || !src) return;
    const displayW = img.naturalWidth || src.width;

    // Ghosted full image outside crop region
    ctx.save();
    ctx.globalAlpha = 0.24;
    drawTransformedImage(ctx, src, src.width, src.height, displayW, CANVAS_BOX, state);
    ctx.restore();

    // Clipped active crop region
    ctx.save();
    traceClipPath(ctx, CANVAS_BOX, state.shape, state.radiusPct);
    ctx.clip();
    if (state.bgMode === 'color') {
      ctx.fillStyle = state.bgColor;
      ctx.fillRect(0, 0, CANVAS_BOX, CANVAS_BOX);
    } else {
      drawCheckerboard(ctx, CANVAS_BOX);
    }
    drawTransformedImage(ctx, src, src.width, src.height, displayW, CANVAS_BOX, state);
    ctx.restore();

    // Crisp crop outline
    ctx.save();
    traceClipPath(ctx, CANVAS_BOX, state.shape, state.radiusPct);
    ctx.strokeStyle = '#20565c';
    ctx.lineWidth = 1.5;
    ctx.stroke();
    ctx.restore();

    for (const [ref, size] of [
      [preview64Ref, 64],
      [preview32Ref, 32]
    ] as const) {
      const pCanvas = ref.current;
      const pCtx = pCanvas?.getContext('2d');
      if (!pCanvas || !pCtx) continue;
      pCtx.clearRect(0, 0, size, size);
      pCtx.save();
      traceClipPath(pCtx, size, state.shape, state.radiusPct);
      pCtx.clip();
      if (state.bgMode === 'color') {
        pCtx.fillStyle = state.bgColor;
        pCtx.fillRect(0, 0, size, size);
      }
      drawTransformedImage(pCtx, src, src.width, src.height, displayW, size, state);
      pCtx.restore();
    }
  }, [loaded, state]);

  function onPointerDown(e: ReactPointerEvent<HTMLCanvasElement>) {
    if (e.button !== 0) return;
    e.currentTarget.setPointerCapture(e.pointerId);
    dragRef.current = {
      pid: e.pointerId,
      startX: e.clientX,
      startY: e.clientY,
      origX: state.offsetX,
      origY: state.offsetY
    };
  }

  function onPointerMove(e: ReactPointerEvent<HTMLCanvasElement>) {
    const d = dragRef.current;
    if (!d || d.pid !== e.pointerId) return;
    pendingOffsetRef.current = {
      x: d.origX + (e.clientX - d.startX),
      y: d.origY + (e.clientY - d.startY)
    };
    if (!rafRef.current) {
      rafRef.current = requestAnimationFrame(() => {
        rafRef.current = 0;
        const next = pendingOffsetRef.current;
        if (next) setState((prev) => ({ ...prev, offsetX: next.x, offsetY: next.y }));
      });
    }
  }

  function onPointerUp(e: ReactPointerEvent<HTMLCanvasElement>) {
    if (dragRef.current?.pid === e.pointerId) dragRef.current = null;
  }

  function onWheel(e: ReactWheelEvent<HTMLCanvasElement>) {
    e.preventDefault();
    const factor = e.deltaY < 0 ? 1.08 : 0.92;
    setState((prev) => ({
      ...prev,
      zoom: Math.min(baseZoom * 6, Math.max(baseZoom * 0.15, prev.zoom * factor))
    }));
  }

  function resetView() {
    setState((prev) => ({
      ...prev,
      zoom: baseZoom,
      offsetX: 0,
      offsetY: 0,
      rotation: 0,
      flipX: false,
      flipY: false
    }));
  }

  function confirmCrop() {
    const img = imgRef.current;
    const src = previewSrcRef.current;
    if (!img || !src) return;
    const out = document.createElement('canvas');
    out.width = state.outputSize;
    out.height = state.outputSize;
    const ctx = out.getContext('2d');
    if (!ctx) return;

    traceClipPath(ctx, state.outputSize, state.shape, state.radiusPct);
    ctx.clip();
    if (state.bgMode === 'color') {
      ctx.fillStyle = state.bgColor;
      ctx.fillRect(0, 0, state.outputSize, state.outputSize);
    }
    const displayW = img.naturalWidth || src.width;
    drawTransformedImage(ctx, src, src.width, src.height, displayW, state.outputSize, state);
    onConfirm(out.toDataURL('image/png'), state.outputSize);
  }

  const zoomPct = Math.round((state.zoom / baseZoom) * 100);

  return (
    <div className="form-page" id="icon-editor-page">
      <div className="icon-editor-shell">
        <header className="form-header">
          <button type="button" className="back-link" data-back onClick={onCancel}>
            <i aria-hidden="true" />
            {backLabel}
          </button>
          <div className="form-title">
            <h1>裁剪与编辑图标</h1>
            <div className="icon-editor-head-actions">
              <button type="button" className="button" onClick={onCancel}>
                取消
              </button>
              <button type="button" className="button primary" disabled={!loaded} onClick={confirmCrop}>
                应用图标
              </button>
            </div>
          </div>
          {loadError ? (
            <p className="form-error" role="alert">{loadError}</p>
          ) : (
            <p className="muted icon-editor-hint">
              原图尺寸 {sourceWidth} × {sourceHeight}，不符合 32/64/128/256 正方形标准，可在此裁剪并选择圆形或方形输出。
            </p>
          )}
        </header>

        <div className="form-scroll">
          <div className="form-fields">
            <div className="icon-editor-workspace">
              <div className="icon-canvas-col">
                <canvas
                  ref={mainCanvasRef}
                  className="icon-crop-canvas"
                  width={CANVAS_BOX}
                  height={CANVAS_BOX}
                  onPointerDown={onPointerDown}
                  onPointerMove={onPointerMove}
                  onPointerUp={onPointerUp}
                  onPointerCancel={onPointerUp}
                  onWheel={onWheel}
                />
                <div className="icon-preview-strip">
                  <div className="icon-preview-item">
                    <canvas ref={preview64Ref} width={64} height={64} />
                    <span>64×64</span>
                  </div>
                  <div className="icon-preview-item">
                    <canvas ref={preview32Ref} width={32} height={32} />
                    <span>32×32</span>
                  </div>
                  <button type="button" className="text-button" onClick={resetView}>
                    重置位置
                  </button>
                </div>
              </div>

              <div className="icon-controls-col">
                <div className="connection-row">
                  <span>裁剪形状</span>
                  <div className="mode-options" role="radiogroup" aria-label="裁剪形状">
                    <label>
                      <input
                        type="radio"
                        name="cropShape"
                        checked={state.shape === 'circle'}
                        onChange={() => setState((s) => ({ ...s, shape: 'circle' }))}
                      />
                      <span>圆形</span>
                    </label>
                    <label>
                      <input
                        type="radio"
                        name="cropShape"
                        checked={state.shape === 'square'}
                        onChange={() => setState((s) => ({ ...s, shape: 'square' }))}
                      />
                      <span>方形</span>
                    </label>
                  </div>
                </div>

                {state.shape === 'square' && (
                  <label className="connection-row">
                    <span>圆角 ({state.radiusPct}%)</span>
                    <input
                      type="range"
                      min={0}
                      max={35}
                      value={state.radiusPct}
                      onChange={(e) => {
                        const radiusPct = Number(e.currentTarget.value);
                        setState((s) => ({ ...s, radiusPct }));
                      }}
                    />
                  </label>
                )}

                <div className="connection-row">
                  <span>输出尺寸</span>
                  <div className="mode-options" role="radiogroup" aria-label="输出尺寸">
                    {OUTPUT_SIZES.map((sz) => (
                      <label key={sz}>
                        <input
                          type="radio"
                          name="outputSize"
                          checked={state.outputSize === sz}
                          onChange={() => setState((s) => ({ ...s, outputSize: sz }))}
                        />
                        <span>{sz}×{sz}</span>
                      </label>
                    ))}
                  </div>
                </div>

                <label className="connection-row">
                  <span>缩放 ({zoomPct}%)</span>
                  <input
                    type="range"
                    min={15}
                    max={600}
                    value={zoomPct}
                    onChange={(e) => {
                      const pct = Number(e.currentTarget.value);
                      setState((s) => ({ ...s, zoom: (baseZoom * pct) / 100 }));
                    }}
                  />
                </label>

                <label className="connection-row">
                  <span>旋转 ({state.rotation}°)</span>
                  <div className="icon-rotate-row">
                    <input
                      type="range"
                      min={-180}
                      max={180}
                      value={state.rotation}
                      onChange={(e) => {
                        const rotation = Number(e.currentTarget.value);
                        setState((s) => ({ ...s, rotation }));
                      }}
                    />
                    <button
                      type="button"
                      className="button"
                      onClick={() => setState((s) => ({ ...s, rotation: ((s.rotation - 90 + 180) % 360) - 180 }))}
                    >
                      -90°
                    </button>
                    <button
                      type="button"
                      className="button"
                      onClick={() => setState((s) => ({ ...s, rotation: ((s.rotation + 90 + 180) % 360) - 180 }))}
                    >
                      +90°
                    </button>
                  </div>
                </label>

                <div className="connection-row">
                  <span>镜像翻转</span>
                  <div className="icon-action-row">
                    <button
                      type="button"
                      className={'button' + (state.flipX ? ' primary' : '')}
                      onClick={() => setState((s) => ({ ...s, flipX: !s.flipX }))}
                    >
                      水平翻转
                    </button>
                    <button
                      type="button"
                      className={'button' + (state.flipY ? ' primary' : '')}
                      onClick={() => setState((s) => ({ ...s, flipY: !s.flipY }))}
                    >
                      垂直翻转
                    </button>
                  </div>
                </div>

                <div className="connection-row">
                  <span>背景填充</span>
                  <div className="icon-bg-row">
                    <div className="mode-options" role="radiogroup" aria-label="背景填充">
                      <label>
                        <input
                          type="radio"
                          name="bgMode"
                          checked={state.bgMode === 'transparent'}
                          onChange={() => setState((s) => ({ ...s, bgMode: 'transparent' }))}
                        />
                        <span>透明</span>
                      </label>
                      <label>
                        <input
                          type="radio"
                          name="bgMode"
                          checked={state.bgMode === 'color'}
                          onChange={() => setState((s) => ({ ...s, bgMode: 'color' }))}
                        />
                        <span>纯色</span>
                      </label>
                    </div>
                    {state.bgMode === 'color' && (
                      <input
                        type="color"
                        aria-label="背景颜色"
                        value={state.bgColor}
                        onChange={(e) => {
                          const bgColor = e.currentTarget.value;
                          setState((s) => ({ ...s, bgColor }));
                        }}
                      />
                    )}
                  </div>
                </div>
              </div>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}
