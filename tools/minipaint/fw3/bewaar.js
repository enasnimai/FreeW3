// In plaats van file-saver: niets komt als leesbaar bestand op schijf, FreeW3 bewaart het.
export default { saveAs: (blob, name) => window.fw3Save(blob, name) };
