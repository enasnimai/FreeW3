// Koppelt de pdf-lezer van Mozilla aan FreeW3: openen, bewaren en melden dat er wijzigingen zijn.
const id = (new URLSearchParams(location.search).get('id') ?? '').match(/^[0-9a-f]{32}$/)?.[0] ?? '';
const send = message => window.chrome?.webview?.postMessage(message);

document.addEventListener('webviewerloaded', () => {
  const options = window.PDFViewerApplicationOptions, app = window.PDFViewerApplication;
  options.setAll({
    disablePreferences: true, defaultUrl: '', viewOnLoad: 1, disableHistory: true, localeProperties: { lang: 'nl' }, viewerCssTheme: 0,
    enableSignatureEditor: true, enableSplitMerge: true, enableMerge: true, enableUpdatedAddImage: true, enableHighlightFloatingButton: true,
    enableNewAltTextWhenAddingImage: false, enableGuessAltText: false,
  });
  app.initializedPromise.then(async () => {
    let name = 'document.pdf', saving = false;
    // Bewaren loopt langs deze drie; gekozen pagina's exporteren roept er geen van aan.
    for (const way of ['save', 'download', 'onSavePages']) {
      const original = app[way].bind(app);
      app[way] = async (...args) => { saving = true; try { return await original(...args); } finally { saving = false; } };
    }
    app.downloadManager.download = async (data, url, filename, changed) => {
      const own = saving && filename === name; // Zonder saving: gekozen pagina's of een bijlage, dus een ander bestand.
      const bytes = data instanceof Uint8Array ? data : new Uint8Array(data);
      // Een kopie: de motor geeft alleen een gewone buffer aan FreeW3 door.
      const answer = await fetch(`/bewaar/${id}?naam=${encodeURIComponent(filename)}&eigen=${own ? 1 : 0}`, { method: 'POST', headers: { 'Content-Type': 'application/octet-stream' }, body: bytes.slice().buffer });
      const result = await answer.json();
      if (result.ok && own) { clean = marks(); report(); }
      else if (!result.ok && result.fout) alert(result.fout);
    };
    if (!id) return;
    const answer = await fetch(`/document/${id}`);
    if (!answer.ok) { document.title = 'Pdf niet meer beschikbaar'; return; }
    name = decodeURIComponent(answer.headers.get('X-Naam') || name);
    await app.open({ data: new Uint8Array(await answer.arrayBuffer()), filename: name });
    app._contentDispositionFilename = name;
    app.setTitle(name);

    // ---- Zijn er wijzigingen die nog niet bewaard zijn? ----
    let clean = null, last = null;
    function marks() {
      const storage = app.pdfDocument?.annotationStorage;
      return `${storage?.size ? storage.modifiedIds?.hash ?? storage.serializable?.hash ?? storage.size : ''}|${app.pdfThumbnailViewer?.hasStructuralChanges() ? JSON.stringify(app.pdfThumbnailViewer.getStructuralChanges()) : ''}|${app._mergedDocumentNeedsSaving === true}`;
    }
    function report() {
      const dirty = app._hasChanges() && marks() !== clean;
      if (dirty !== last) send({ pdf: 'gewijzigd', waarde: last = dirty });
    }
    setInterval(report, 700);

    // ---- Pagina's draaien: de gekozen pagina's in de zijbalk, of anders de pagina die je ziet ----
    const turn = document.createElement('button');
    turn.id = 'freew3Draaien'; turn.type = 'button'; turn.className = 'toolbarButton'; turn.tabIndex = 0;
    turn.title = "Pagina draaien. Kies in de zijbalk eerst de pagina's als je er meer wilt draaien.";
    turn.innerHTML = '<span>Pagina draaien</span>';
    document.getElementById('editorModeButtons').before(turn);
    turn.onclick = async () => {
      turn.disabled = true;
      try {
        app.pdfViewer._layerProperties.annotationEditorUIManager?.endCurrentEditing();
        const chosen = [...document.querySelectorAll('#thumbnailsView input[type=checkbox]')].flatMap((box, i) => box.checked ? [i] : []);
        const page = app.page, changes = app.pdfThumbnailViewer?.hasStructuralChanges() ? app.pdfThumbnailViewer.getStructuralChanges() : null;
        const now = changes ? await app.pdfDocument.extractPages(changes.pageInfos, changes.copyLevels)
          : app.pdfDocument.annotationStorage.size > 0 ? await app.pdfDocument.saveDocument() : await app.pdfDocument.getData();
        const { PDFDocument, degrees } = await import('../pdf-lib/pdf-lib.esm.min.js');
        const file = await PDFDocument.load(now, { updateMetadata: false });
        for (const index of chosen.length ? chosen : [page - 1]) { const p = file.getPage(index); p.setRotation(degrees((p.getRotation().angle + 90) % 360)); }
        const data = await file.save({ updateFieldAppearances: false });
        document.querySelectorAll('#thumbnailsView input[type=checkbox]:checked').forEach(box => box.click()); // De keuze zou anders onzichtbaar blijven gelden.
        await app.open({ data, filename: name });
        app._contentDispositionFilename = name;
        app._mergedDocumentNeedsSaving = true;
        clean = null;
        app.eventBus.on('pagesloaded', () => { app.page = page; }, { once: true });
      } catch (error) { alert(/encrypt/i.test(error.message) ? 'Deze pdf is beveiligd; draaien kan niet.' : `Draaien lukte niet: ${error.message}`); }
      finally { turn.disabled = false; }
    };
    window.freew3 = { report, marks };
    send({ pdf: 'open' });
  });
});
