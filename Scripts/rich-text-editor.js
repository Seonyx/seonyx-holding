// ============================================
// Rich Text Editor — run-based contenteditable engine
//
// Renders a paragraph as an ordered list of "runs" (styled text
// fragments, mirroring the server's InlineRun/ParagraphRun shape)
// inside a contenteditable div, and keeps that list in sync with
// what the user types/selects/styles.
//
// Public surface (window._richTextEditor):
//   getRuns()          -> current coalesced run list (for save)
//   setRuns(runs)       -> replace the model and re-render
//   isReady()           -> true once initialised
//   focus()             -> focus the editable root
//
// Internal API other rich-text-*.js modules (Half B) may call:
//   RTE.getSelectionRunRange(explicitRange)
//   RTE.getRunsRaw()
//   RTE.splitRunAtOffset(runIndex, offset)
//   RTE.normaliseRangeToRuns(sel)
//   RTE.applyStyleToRange(range, propName, value)   -- boolean/string props, null clears
//   RTE.applyEmphType(range, emphType)               -- also sets isEmph true if needed
//   RTE.toggleStyleForRange(propName, range)         -- e.g. small caps; no collapsed support
//   RTE.clearFormatting()                            -- strips all styling from the whole paragraph
//   RTE.coalesceAndRerender()
// ============================================

(function () {
    'use strict';

    var root = document.getElementById('paragraphEditable');
    if (!root) return; // Only run on the editor page

    // ------------------------------------------------------------
    // Model
    // ------------------------------------------------------------

    // Each run: { text, isEmph, emphType, isStrong, isSmallCaps, overlayType, isBreak }
    var runs = [];
    var ready = false;
    var pendingStyleOverrides = null; // { isStrong, isEmph } or null

    function emptyRun() {
        return {
            text: '',
            isEmph: false,
            emphType: null,
            isStrong: false,
            isSmallCaps: false,
            overlayType: null,
            isBreak: false
        };
    }

    function cloneRun(r) {
        return {
            text: r.text,
            isEmph: r.isEmph,
            emphType: r.emphType,
            isStrong: r.isStrong,
            isSmallCaps: r.isSmallCaps,
            overlayType: r.overlayType,
            isBreak: r.isBreak
        };
    }

    function sameStyle(a, b) {
        return a.isEmph === b.isEmph &&
            a.emphType === b.emphType &&
            a.isStrong === b.isStrong &&
            a.isSmallCaps === b.isSmallCaps &&
            a.overlayType === b.overlayType &&
            a.isBreak === b.isBreak &&
            !a.isBreak;
    }

    // Mirrors Services/InlineXmlRunConverter.cs Coalesce() -- merge
    // adjacent runs with identical style (except IsBreak runs, which
    // always stay separate markers).
    function coalesce(list) {
        var result = [];
        for (var i = 0; i < list.length; i++) {
            var r = list[i];
            if (result.length > 0 && sameStyle(result[result.length - 1], r)) {
                result[result.length - 1].text = (result[result.length - 1].text || '') + (r.text || '');
            } else {
                result.push(cloneRun(r));
            }
        }
        return result;
    }

    // ------------------------------------------------------------
    // Rendering: model -> DOM
    // ------------------------------------------------------------

    function buildRunNode(run, index) {
        if (run.isBreak) {
            var br = document.createElement('br');
            br.className = 'rte-break';
            br.setAttribute('data-run-index', String(index));
            // A line break inside an overlay belongs to it: carried here so
            // domToModel (run before every save) reads it back, and so
            // markOverlayEdges draws the overlay as one bubble across it.
            if (run.overlayType) br.setAttribute('data-overlay-type', run.overlayType);
            return br;
        }

        var span = document.createElement('span');
        span.setAttribute('data-run-index', String(index));
        var classes = [];
        if (run.isStrong) classes.push('rte-strong');
        if (run.isEmph) classes.push('rte-emph');
        if (run.isSmallCaps) classes.push('rte-smallcaps');
        if (run.overlayType) {
            classes.push('rte-overlay');
            span.setAttribute('data-overlay-type', run.overlayType);
        }
        if (run.emphType) {
            span.setAttribute('data-emph-type', run.emphType);
        }
        span.className = classes.join(' ');
        span.textContent = run.text || '';
        return span;
    }

    function renderRuns() {
        root.innerHTML = '';
        if (runs.length === 0) {
            // Keep a single empty run so there's always something to type into.
            runs = [emptyRun()];
        }
        for (var i = 0; i < runs.length; i++) {
            root.appendChild(buildRunNode(runs[i], i));
        }
        reindexSpans();
        updateToolbarState();
    }

    // After any structural change, data-run-index attributes must match
    // the current array positions exactly (splits/merges shift them).
    function reindexSpans() {
        var children = root.childNodes;
        var i = 0;
        for (var c = 0; c < children.length; c++) {
            var node = children[c];
            if (node.nodeType === 1) {
                node.setAttribute('data-run-index', String(i));
                i++;
            }
        }
        markOverlayEdges();
    }

    // One overlay is usually several runs (bold, plain, italic...), each
    // its own flat span. So that it draws as ONE bubble, only the span
    // that starts it gets the left cap (rte-overlay-start) and only the
    // span that ends it gets the right cap (rte-overlay-end). A line break
    // carrying the same overlay type continues the bubble; a different
    // type, or no overlay, ends it.
    function markOverlayEdges() {
        var els = [];
        for (var c = 0; c < root.childNodes.length; c++) {
            if (root.childNodes[c].nodeType === 1) els.push(root.childNodes[c]);
        }
        for (var i = 0; i < els.length; i++) {
            var el = els[i];
            var type = el.getAttribute('data-overlay-type');
            var isOverlaySpan = !!type && el.tagName !== 'BR';
            el.classList.toggle('rte-overlay-start', isOverlaySpan && !sameOverlayType(els[i - 1], type));
            el.classList.toggle('rte-overlay-end', isOverlaySpan && !sameOverlayType(els[i + 1], type));
        }
    }

    function sameOverlayType(el, type) {
        return !!el && el.getAttribute('data-overlay-type') === type;
    }

    // ------------------------------------------------------------
    // Selection <-> model mapping
    // ------------------------------------------------------------

    function findRunSpan(node) {
        while (node && node !== root) {
            if (node.nodeType === 1 && node.hasAttribute && node.hasAttribute('data-run-index')) {
                return node;
            }
            node = node.parentNode;
        }
        return null;
    }

    // Returns { startRun, startOffset, endRun, endOffset } in model
    // coordinates for the given Range (or the live window selection if
    // none is passed), or null if it isn't inside the editable root.
    // Accepting an explicit Range lets callers use a selection captured
    // earlier (e.g. on mousedown, before a toolbar button click steals
    // focus and collapses/replaces the live selection).
    function getSelectionRunRange(explicitRange) {
        var range = explicitRange;
        if (!range) {
            var sel = window.getSelection();
            if (!sel || sel.rangeCount === 0) return null;
            range = sel.getRangeAt(0);
        }
        if (!root.contains(range.startContainer) || !root.contains(range.endContainer)) return null;

        var startSpan = findRunSpan(range.startContainer);
        var endSpan = findRunSpan(range.endContainer);
        if (!startSpan || !endSpan) return null;

        var startRun = parseInt(startSpan.getAttribute('data-run-index'), 10);
        var endRun = parseInt(endSpan.getAttribute('data-run-index'), 10);

        return {
            startRun: startRun,
            startOffset: range.startOffset,
            endRun: endRun,
            endOffset: range.endOffset,
            collapsed: range.collapsed
        };
    }

    // Splits run[runIndex] at the given character offset into two runs
    // with identical style. Returns the index of the new run that
    // begins at `offset` (i.e. the "right half"). No-op (returns
    // runIndex unchanged) if offset is at a run boundary already.
    function splitRunAtOffset(runIndex, offset) {
        var run = runs[runIndex];
        if (!run || run.isBreak) return runIndex;
        var text = run.text || '';
        if (offset <= 0) return runIndex;
        if (offset >= text.length) return runIndex + 1;

        var left = cloneRun(run);
        left.text = text.substring(0, offset);
        var right = cloneRun(run);
        right.text = text.substring(offset);

        runs.splice(runIndex, 1, left, right);
        return runIndex + 1;
    }

    // Normalises a selection range to whole-run boundaries by splitting
    // the start/end runs as needed, and returns the resulting
    // [firstIndex, lastIndex] inclusive range of whole runs covered.
    //
    // Splits the end boundary first (so its own split, confined to
    // sel.endRun, never disturbs the still-unprocessed start position),
    // then the start boundary. The start-split, when it happens, always
    // inserts a new run at array position sel.startRun -- which is always
    // at or before endRunIndex's current position for any valid
    // (non-inverted) selection, whether start and end were originally the
    // same run or different runs -- so endRunIndex must shift by one
    // whenever the start-split actually occurs, unconditionally.
    function normaliseRangeToRuns(sel) {
        var startRunIndex = sel.startRun;
        var startOffset = sel.startOffset;
        var endRunIndex = sel.endRun;
        var endOffset = sel.endOffset;

        // A boundary sitting exactly at a run seam is ambiguous -- it can
        // legitimately be reported as either "offset 0 of the next run" or
        // "offset (length) of the previous run", and different browsers
        // pick different sides for the SAME on-screen selection. Chromium
        // anchors a selection start to the following run; Firefox anchors
        // it to the end of the preceding run instead (confirmed via a
        // real-browser trace: selecting a word immediately preceded by
        // more text reports startRun as the PREVIOUS run with startOffset
        // equal to that run's full length, not the word's own run at
        // offset 0). Left unhandled, this run never gets excluded and the
        // "previous" run's text (which the user never selected) gets
        // pulled into the mutation.
        if (startRunIndex < endRunIndex && startOffset === (runs[startRunIndex].text || '').length) {
            startRunIndex += 1;
            startOffset = 0;
        }

        // The mirror case at the end boundary: offset 0 of a run after
        // startRun selects none of that run's text (this is what
        // double-click word-select commonly produces in Chromium when the
        // word is followed by more text) -- treat the previous run as the
        // real last run instead, or the mutation would spill onto text the
        // user never selected.
        if (endRunIndex > startRunIndex && endOffset === 0) {
            endRunIndex -= 1;
            endOffset = (runs[endRunIndex].text || '').length;
        }

        if (endOffset > 0 && endOffset < (runs[endRunIndex].text || '').length) {
            splitRunAtOffset(endRunIndex, endOffset);
            // run at endRunIndex is now the left half (still selected);
            // the tail we don't want is at endRunIndex + 1.
        }

        if (startOffset > 0 && startOffset < (runs[startRunIndex].text || '').length) {
            startRunIndex = splitRunAtOffset(startRunIndex, startOffset);
            endRunIndex += 1;
        }

        return { first: startRunIndex, last: endRunIndex };
    }

    // Absolute character offset (from the start of the whole paragraph) of
    // the given run-index + in-run-offset, against a caller-supplied runs
    // array (so it can be measured against either the pre- or
    // post-mutation array).
    function absoluteOffset(list, runIndex, inRunOffset) {
        var total = 0;
        for (var i = 0; i < runIndex; i++) {
            total += (list[i] && list[i].text || '').length;
        }
        return total + inRunOffset;
    }

    // Restores the on-screen selection to the same SPAN OF TEXT the user
    // had selected before a toggle+coalesce, rather than to the run
    // indices that used to bound it. Run indices are not stable across a
    // toggle: un-bolding a word and coalescing it back into its
    // now-identically-styled neighbours can merge several runs into one,
    // so the old [firstIndex, lastIndex] can land on a single run that
    // spans far more text than the user actually selected (visually
    // "highlighting the whole sentence" even though the underlying model
    // is correct) -- measuring in absolute character offsets is immune to
    // however much merging/splitting the mutation did.
    function restoreSelectionByCharOffset(startAbs, endAbs) {
        reindexSpans();
        var children = root.childNodes;
        var pos = 0;
        var startNode = null, startOffset = 0, endNode = null, endOffset = 0;
        for (var i = 0; i < children.length; i++) {
            var node = children[i];
            var len = (node.textContent || '').length;
            if (startNode === null && startAbs <= pos + len) {
                startNode = node;
                startOffset = startAbs - pos;
            }
            if (endAbs <= pos + len) {
                endNode = node;
                endOffset = endAbs - pos;
                break;
            }
            pos += len;
        }
        if (!startNode || !endNode || !startNode.firstChild || !endNode.firstChild) return;

        var range = document.createRange();
        try {
            range.setStart(startNode.firstChild, startOffset);
            range.setEnd(endNode.firstChild, endOffset);
            var sel = window.getSelection();
            sel.removeAllRanges();
            sel.addRange(range);
        } catch (e) { /* best-effort */ }
    }

    // ------------------------------------------------------------
    // Style toggling (Bold / Italic and, for Half B, other flags)
    // ------------------------------------------------------------

    function allRunsHaveFlag(firstIndex, lastIndex, propName) {
        for (var i = firstIndex; i <= lastIndex; i++) {
            if (!runs[i][propName]) return false;
        }
        return true;
    }

    // explicitRange is a raw DOM Range (e.g. a captured selection handed
    // in from rich-text-context-menu.js/rich-text-dialogs.js) -- this
    // converts it to run-index coordinates via getSelectionRunRange
    // before normalising, exactly like toggleStyle/toggleStyleForRange
    // do. A no-op if the range doesn't resolve to a valid selection.
    function applyStyleToRange(explicitRange, propName, value) {
        var sel = getSelectionRunRange(explicitRange);
        if (!sel) return;
        var norm = normaliseRangeToRuns(sel);
        for (var i = norm.first; i <= norm.last; i++) {
            runs[i][propName] = value;
        }
        runs = coalesce(runs);
        renderRuns();
        markDirty();
    }

    // "Mark as overlay": like applyStyleToRange(range, 'overlayType', type)
    // but first pulls both ends of the selection in past whitespace and
    // line breaks. A drag that starts or ends on a space (almost invisible
    // when selected) would otherwise give that space an overlay of its own.
    // Spaces inside the selection are kept. A no-op if nothing but
    // whitespace is selected.
    function applyOverlay(explicitRange, overlayType) {
        var sel = getSelectionRunRange(explicitRange);
        if (!sel) return;
        sel = trimSelectionEdges(sel);
        if (!sel) return;
        var norm = normaliseRangeToRuns(sel);
        for (var i = norm.first; i <= norm.last; i++) {
            runs[i].overlayType = overlayType;
        }
        runs = coalesce(runs);
        renderRuns();
        markDirty();
    }

    // Model length of a run: a break counts as one unit.
    function runLength(run) {
        return run.isBreak ? 1 : (run.text || '').length;
    }

    function isBlankUnit(run, offset) {
        return run.isBreak || /\s/.test((run.text || '').charAt(offset));
    }

    // Returns sel with its start moved forward and its end moved back past
    // whitespace/breaks (crossing runs as needed), or null if nothing else
    // is selected. Both ends finish inside text, never on a run seam.
    function trimSelectionEdges(sel) {
        var sRun = sel.startRun, sOff = sel.startOffset;
        var eRun = sel.endRun, eOff = sel.endOffset;
        function before() { return sRun < eRun || (sRun === eRun && sOff < eOff); }

        while (before()) {
            if (sOff >= runLength(runs[sRun])) { sRun++; sOff = 0; continue; }
            if (isBlankUnit(runs[sRun], sOff)) { sOff++; continue; }
            break;
        }
        while (before()) {
            if (eOff <= 0) { eRun--; eOff = runLength(runs[eRun]); continue; }
            if (isBlankUnit(runs[eRun], eOff - 1)) { eOff--; continue; }
            break;
        }
        if (!before()) return null;
        return { startRun: sRun, startOffset: sOff, endRun: eRun, endOffset: eOff, collapsed: false };
    }

    // Strips ALL styling (bold, italic, emphasis type, small caps, overlay)
    // from every run in the paragraph, regardless of selection -- text and
    // line breaks (isBreak runs) are untouched. Coalesces down to a single
    // plain run (or a plain run either side of each break), since every
    // run now shares identical (empty) style. A whole-paragraph reset, not
    // a range-based mutation, so it doesn't go through
    // normaliseRangeToRuns/getSelectionRunRange at all.
    function clearFormatting() {
        for (var i = 0; i < runs.length; i++) {
            runs[i].isStrong = false;
            runs[i].isEmph = false;
            runs[i].emphType = null;
            runs[i].isSmallCaps = false;
            runs[i].overlayType = null;
        }
        runs = coalesce(runs);
        renderRuns();
        markDirty();
    }

    // Sets emphType on every run in range, and -- since emphasis type is
    // meaningless without emphasis itself -- also sets isEmph true on any
    // run that doesn't already have it. Deliberately a single function
    // rather than two sequential applyStyleToRange calls: each call
    // independently normalises/coalesces/re-renders, so chaining two
    // calls against the same (pre-first-call) range indices risks the
    // exact class of index-inversion bug already found once in
    // normaliseRangeToRuns. "Remove emphasis type" does NOT need this --
    // it only clears emphType, deliberately leaving isEmph alone, so it
    // goes through plain applyStyleToRange(range, 'emphType', null).
    //
    // explicitRange is a raw DOM Range, same convention as
    // applyStyleToRange above -- converted via getSelectionRunRange
    // before normalising.
    function applyEmphType(explicitRange, emphType) {
        var sel = getSelectionRunRange(explicitRange);
        if (!sel) return;
        var norm = normaliseRangeToRuns(sel);
        for (var i = norm.first; i <= norm.last; i++) {
            runs[i].emphType = emphType;
            if (emphType && !runs[i].isEmph) runs[i].isEmph = true;
        }
        runs = coalesce(runs);
        renderRuns();
        markDirty();
    }

    // Shared core of the non-collapsed-selection toggle behaviour: flip
    // propName on every run in range (if all already set, clear all;
    // else set all), coalesce, re-render, restore the selection over the
    // (possibly now-different) run range. Used by both toggleStyle
    // (Bold/Italic, which also handles the collapsed-cursor
    // type-here-styled case) and toggleStyleForRange (Half B's menu
    // actions, e.g. small caps, which never see a collapsed selection
    // since the context menu is suppressed in that case).
    function toggleStyleOverRange(norm, propName) {
        // Captured in absolute character offsets, against the PRE-mutation
        // runs array, before coalesce() can merge norm.first/norm.last
        // away -- see restoreSelectionByCharOffset for why run indices
        // alone aren't safe to reuse after this point.
        var selStartAbs = absoluteOffset(runs, norm.first, 0);
        var selEndAbs = absoluteOffset(runs, norm.last, (runs[norm.last].text || '').length);

        var allSet = allRunsHaveFlag(norm.first, norm.last, propName);
        for (var i = norm.first; i <= norm.last; i++) {
            runs[i][propName] = !allSet;
        }
        runs = coalesce(runs);
        renderRuns();
        root.focus();
        restoreSelectionByCharOffset(selStartAbs, selEndAbs);
        markDirty();
    }

    function toggleStyle(propName, explicitRange) {
        var sel = getSelectionRunRange(explicitRange);
        if (!sel) return;

        if (sel.collapsed) {
            // No active selection: toggle the "type here styled" state
            // for the next character(s) typed, rather than editing runs.
            if (!pendingStyleOverrides) pendingStyleOverrides = {};
            var current = pendingStyleOverrides[propName];
            if (current === undefined) {
                var runAtCursor = runs[sel.startRun];
                current = runAtCursor ? !!runAtCursor[propName] : false;
            }
            pendingStyleOverrides[propName] = !current;
            updateToolbarState();
            return;
        }

        toggleStyleOverRange(normaliseRangeToRuns(sel), propName);
    }

    // Half B entry point: toggles propName over an explicit Range with no
    // collapsed-selection handling (the context menu that calls this is
    // already suppressed on a collapsed selection, so that branch would
    // never be exercised here -- see rich-text-context-menu.js).
    function toggleStyleForRange(propName, explicitRange) {
        var sel = getSelectionRunRange(explicitRange);
        if (!sel || sel.collapsed) return;
        toggleStyleOverRange(normaliseRangeToRuns(sel), propName);
    }

    function updateToolbarState() {
        var sel = getSelectionRunRange();
        var strongActive = false, emphActive = false;
        if (sel) {
            var idx = sel.startRun;
            if (pendingStyleOverrides && pendingStyleOverrides.isStrong !== undefined) {
                strongActive = pendingStyleOverrides.isStrong;
            } else if (runs[idx]) {
                strongActive = !!runs[idx].isStrong;
            }
            if (pendingStyleOverrides && pendingStyleOverrides.isEmph !== undefined) {
                emphActive = pendingStyleOverrides.isEmph;
            } else if (runs[idx]) {
                emphActive = !!runs[idx].isEmph;
            }
        }
        if (btnBold) btnBold.classList.toggle('active', strongActive);
        if (btnItalic) btnItalic.classList.toggle('active', emphActive);
    }

    // ------------------------------------------------------------
    // Typing (fast path) and structural edits (beforeinput)
    // ------------------------------------------------------------

    function markDirty() {
        root.dispatchEvent(new Event('input', { bubbles: true }));
    }

    // Rebuilds the run list from the live DOM. Safety net for paste
    // and a pre-save consistency check -- not the steady-state path.
    function domToModel() {
        var result = [];
        var children = root.childNodes;
        for (var i = 0; i < children.length; i++) {
            var node = children[i];
            if (node.nodeType === 3) {
                // Stray text node (shouldn't normally happen) -- treat as
                // an unstyled run.
                if (node.textContent) {
                    var r = emptyRun();
                    r.text = node.textContent;
                    result.push(r);
                }
                continue;
            }
            if (node.nodeType !== 1) continue;

            if (node.tagName === 'BR') {
                var br = emptyRun();
                br.isBreak = true;
                br.text = null;
                br.overlayType = node.getAttribute('data-overlay-type') || null;
                result.push(br);
                continue;
            }

            var run = emptyRun();
            run.text = node.textContent || '';
            run.isStrong = node.classList.contains('rte-strong');
            run.isEmph = node.classList.contains('rte-emph');
            run.isSmallCaps = node.classList.contains('rte-smallcaps');
            run.overlayType = node.getAttribute('data-overlay-type') || null;
            run.emphType = node.getAttribute('data-emph-type') || null;
            if (run.text.length > 0) result.push(run);
        }
        runs = coalesce(result.length > 0 ? result : [emptyRun()]);
    }

    root.addEventListener('beforeinput', function (e) {
        if (e.inputType === 'formatBold' || e.inputType === 'formatItalic') {
            // Chrome's native contenteditable Ctrl+B/Ctrl+I handling fires
            // its own beforeinput (inputType formatBold/formatItalic) and
            // mutates the DOM natively (wrapping/rewrapping text, and
            // observed to corrupt or delete existing rte-* spans) -- this
            // races with and fights our own keydown handler's toggleStyle()
            // call for the exact same keypress, corrupting the model/DOM
            // sync (runs.length and the live DOM silently diverging).
            // The keydown handler's preventDefault() stops the *keypress*
            // default, but not this separate native formatting command --
            // must be blocked here too.
            e.preventDefault();
            return;
        }
        if (e.inputType === 'insertParagraph' || e.inputType === 'insertLineBreak') {
            // Enter (insertParagraph) and Shift+Enter (insertLineBreak) both
            // insert a break run -- paragraph breaks are handled at the
            // Paragraph level, not inside one. Left to the browser, Enter
            // creates a block element and Shift+Enter types a literal
            // newline into the run's text (no break run at all).
            e.preventDefault();
            insertBreakAtCursor();
            return;
        }

        if (pendingStyleOverrides && (e.inputType === 'insertText' || e.inputType === 'insertCompositionText')) {
            // A style was toggled with no active selection (Bold/Italic
            // clicked at a collapsed cursor) -- the next characters typed
            // must land in a NEW run carrying that style, not the run the
            // cursor happens to be sitting in. Insert manually rather than
            // letting the browser type into the existing (wrongly-styled)
            // span.
            e.preventDefault();
            insertStyledTextAtCursor(e.data || '');
        }
        // Plain character insertion/deletion with no pending style is
        // left to the browser's native contenteditable behaviour; the
        // resulting DOM is synced back into the model on the subsequent
        // 'input' event (fast path below), not intercepted here.
    });

    function insertStyledTextAtCursor(text) {
        var sel = getSelectionRunRange();
        if (!sel || !text) return;
        var norm = normaliseRangeToRuns(sel);
        if (norm.last >= norm.first) {
            runs.splice(norm.first, norm.last - norm.first + 1);
        }
        var newRun = applyPending(emptyRun());
        newRun.text = text;
        runs.splice(norm.first, 0, newRun);
        pendingStyleOverrides = null;

        runs = coalesce(runs);
        renderRuns();
        // Place the cursor after the inserted text, inside the new run.
        placeCursorAtRunEnd(Math.min(norm.first, runs.length - 1));
        markDirty();
    }

    function placeCursorAtRunEnd(runIndex) {
        reindexSpans();
        var children = root.childNodes;
        for (var i = 0; i < children.length; i++) {
            var idx = parseInt(children[i].getAttribute && children[i].getAttribute('data-run-index'), 10);
            if (idx === runIndex && children[i].firstChild) {
                var range = document.createRange();
                var textNode = children[i].firstChild;
                range.setStart(textNode, textNode.length || 0);
                range.collapse(true);
                var sel = window.getSelection();
                sel.removeAllRanges();
                sel.addRange(range);
                return;
            }
        }
    }

    function insertBreakAtCursor() {
        var sel = getSelectionRunRange();
        if (!sel) return;
        var insertAt;
        if (sel.collapsed) {
            // Split the run the cursor sits in; splitRunAtOffset returns
            // the index the break belongs at (before the run at offset 0,
            // after it at its end, between the halves otherwise).
            insertAt = runs[sel.startRun].isBreak
                ? sel.startRun + (sel.startOffset > 0 ? 1 : 0)
                : splitRunAtOffset(sel.startRun, sel.startOffset);
        } else {
            // Remove the selected content first, matching typical
            // "typing replaces selection" semantics.
            var norm = normaliseRangeToRuns(sel);
            runs.splice(norm.first, norm.last - norm.first + 1);
            insertAt = norm.first;
        }

        // Inside an overlay (the same type on both sides), the break and
        // the text typed after it stay in the overlay.
        var prev = runs[insertAt - 1], next = runs[insertAt];
        var overlayType = (prev && next && prev.overlayType && prev.overlayType === next.overlayType)
            ? prev.overlayType : null;

        var breakRun = emptyRun();
        breakRun.isBreak = true;
        breakRun.text = null;
        breakRun.overlayType = overlayType;
        var after = applyPending(emptyRun());
        after.overlayType = overlayType;
        runs.splice(insertAt, 0, breakRun, after);
        pendingStyleOverrides = null;

        var breaksBefore = 0;
        for (var i = 0; i < insertAt; i++) {
            if (runs[i].isBreak) breaksBefore++;
        }

        runs = coalesce(runs);
        renderRuns();
        placeCursorAfterBreak(breaksBefore);
        markDirty();
    }

    // Collapsed cursor at the start of whatever follows the (n+1)th break
    // (n = breaksBefore). Found by counting breaks because coalescing can
    // merge the empty run after the break into the run that follows it.
    // Selecting that whole run instead (as this used to) would make the
    // next keystroke replace its text.
    function placeCursorAfterBreak(breaksBefore) {
        var els = [];
        for (var c = 0; c < root.childNodes.length; c++) {
            if (root.childNodes[c].nodeType === 1) els.push(root.childNodes[c]);
        }
        var seen = 0;
        for (var i = 0; i < els.length; i++) {
            if (els[i].tagName !== 'BR') continue;
            if (seen++ < breaksBefore) continue;
            var range = document.createRange();
            var nextEl = els[i + 1];
            if (nextEl && nextEl.tagName !== 'BR') {
                range.setStart(nextEl.firstChild || nextEl, 0);
            } else {
                range.setStartAfter(els[i]);
            }
            range.collapse(true);
            var s = window.getSelection();
            s.removeAllRanges();
            s.addRange(range);
            return;
        }
    }

    function applyPending(run) {
        if (!pendingStyleOverrides) return run;
        if (pendingStyleOverrides.isStrong !== undefined) run.isStrong = pendingStyleOverrides.isStrong;
        if (pendingStyleOverrides.isEmph !== undefined) run.isEmph = pendingStyleOverrides.isEmph;
        return run;
    }

    // Fast-path sync: after the browser's own contenteditable typing
    // mutates the DOM, pull just the affected run's text back into the
    // model rather than rebuilding everything.
    root.addEventListener('input', function (e) {
        if (!ready) return;

        // Normal typing with a pending style is handled synchronously in
        // the 'beforeinput' listener above (insertStyledTextAtCursor),
        // which clears pendingStyleOverrides itself. This branch only
        // catches edge cases beforeinput doesn't fully cover on some
        // browsers (IME composition) -- best-effort fallback: rebuild
        // from the DOM as-is and drop the stale pending flag rather than
        // risk applying it to the wrong text.
        if (pendingStyleOverrides) {
            domToModel();
            pendingStyleOverrides = null;
            reindexSpans();
            updateToolbarState();
            return;
        }

        // Fast path: sync each existing span's text from the DOM,
        // handling runs that vanished (deleted) or appeared (rare, e.g.
        // autocorrect) by falling back to a full rebuild when the
        // number of element children no longer matches the model length.
        var elementChildren = 0;
        for (var i = 0; i < root.childNodes.length; i++) {
            if (root.childNodes[i].nodeType === 1) elementChildren++;
        }

        if (elementChildren !== runs.length) {
            domToModel();
            reindexSpans();
            updateToolbarState();
            return;
        }

        for (var c = 0; c < root.childNodes.length; c++) {
            var node = root.childNodes[c];
            if (node.nodeType !== 1) continue;
            var idx = parseInt(node.getAttribute('data-run-index'), 10);
            if (isNaN(idx) || !runs[idx]) continue;
            if (node.tagName === 'BR') continue; // break runs carry no text
            runs[idx].text = node.textContent || '';
        }
        updateToolbarState();
    });

    root.addEventListener('paste', function (e) {
        e.preventDefault();
        var text = (e.clipboardData || window.clipboardData).getData('text/plain');
        if (!text) return;
        document.execCommand('insertText', false, text);
        // Native insertText fires 'input' afterwards, syncing via the
        // fast path above -- plain text only, per project decision.
    });

    // selectionchange only ever fires on document, never on an arbitrary
    // element -- registering it directly on root would silently never fire.
    document.addEventListener('selectionchange', function () {
        if (document.activeElement === root || root.contains(document.activeElement)) {
            updateToolbarState();
        }
    });

    // ------------------------------------------------------------
    // Toolbar wiring + keyboard shortcuts
    // ------------------------------------------------------------

    var btnBold = document.getElementById('rteBold');
    var btnItalic = document.getElementById('rteItalic');

    // Capture the user's selection on mousedown, BEFORE the button steals
    // focus away from the editable root. By the time a 'click' handler
    // runs, focus has already moved to the button and window.getSelection()
    // no longer reflects what the user highlighted -- calling root.focus()
    // at that point doesn't restore it, it creates a fresh (often
    // "select everything") selection instead. preventDefault() on
    // mousedown itself stops the focus shift from happening at all, so
    // the original selection survives untouched into the click handler.
    var savedSelectionRange = null;

    function captureSelectionOnMouseDown(e) {
        e.preventDefault(); // keeps focus (and the current selection) in root
        var sel = window.getSelection();
        if (sel && sel.rangeCount > 0 && root.contains(sel.getRangeAt(0).commonAncestorContainer)) {
            savedSelectionRange = sel.getRangeAt(0).cloneRange();
        }
    }

    if (btnBold) {
        btnBold.addEventListener('mousedown', captureSelectionOnMouseDown);
        btnBold.addEventListener('click', function (e) {
            e.preventDefault();
            toggleStyle('isStrong', savedSelectionRange);
        });
    }
    if (btnItalic) {
        btnItalic.addEventListener('mousedown', captureSelectionOnMouseDown);
        btnItalic.addEventListener('click', function (e) {
            e.preventDefault();
            toggleStyle('isEmph', savedSelectionRange);
        });
    }

    var btnClearFormatting = document.getElementById('rteClearFormatting');
    if (btnClearFormatting) {
        // No selection to preserve -- this acts on the whole paragraph
        // regardless of what's selected -- but still prevent the button
        // click from stealing focus, for consistency with Bold/Italic and
        // so the cursor position in the editable is left undisturbed.
        btnClearFormatting.addEventListener('mousedown', function (e) { e.preventDefault(); });
        btnClearFormatting.addEventListener('click', function (e) {
            e.preventDefault();
            clearFormatting();
        });
    }

    root.addEventListener('keydown', function (e) {
        if (e.ctrlKey && !e.shiftKey && (e.key === 'b' || e.key === 'B')) {
            e.preventDefault();
            e.stopPropagation();
            toggleStyle('isStrong');
            return;
        }
        if (e.ctrlKey && !e.shiftKey && (e.key === 'i' || e.key === 'I')) {
            e.preventDefault();
            e.stopPropagation();
            toggleStyle('isEmph');
            return;
        }
        if (e.key === 'Enter') {
            // Both plain Enter and Shift+Enter insert an inline line
            // break (handled by the 'beforeinput' insertParagraph
            // listener above) -- a full paragraph break is a separate
            // DB row, created via Insert After, not via Enter here.
            // Stop propagation so book-editor.js's document-level
            // handler (which has no Enter binding today, but this keeps
            // intent explicit) never sees it either.
            e.stopPropagation();
            return;
        }
    });

    // ------------------------------------------------------------
    // Load / save
    // ------------------------------------------------------------

    function loadInitialRuns() {
        var payload = document.getElementById('paragraphRunsInit');
        if (!payload) return [emptyRun()];
        try {
            var parsed = JSON.parse(payload.textContent || payload.innerText || '[]');
            if (!parsed || parsed.length === 0) return [emptyRun()];
            return parsed;
        } catch (e) {
            return [emptyRun()];
        }
    }

    function getRuns() {
        // Pre-save consistency check: reconcile model with actual DOM
        // state before serialising, in case fast-path sync drifted.
        domToModel();
        return runs;
    }

    function setRuns(newRuns) {
        runs = coalesce(newRuns && newRuns.length > 0 ? newRuns : [emptyRun()]);
        renderRuns();
    }

    runs = coalesce(loadInitialRuns());
    renderRuns();
    ready = true;

    window._richTextEditor = {
        getRuns: getRuns,
        setRuns: setRuns,
        isReady: function () { return ready; },
        focus: function () { root.focus(); },
        // Internal API for Half B (context menu / overlay dialogs)
        getSelectionRunRange: getSelectionRunRange,
        splitRunAtOffset: splitRunAtOffset,
        normaliseRangeToRuns: normaliseRangeToRuns,
        applyStyleToRange: applyStyleToRange,
        applyOverlay: applyOverlay,
        applyEmphType: applyEmphType,
        toggleStyleForRange: toggleStyleForRange,
        clearFormatting: clearFormatting,
        coalesceAndRerender: function () { runs = coalesce(runs); renderRuns(); markDirty(); },
        getRunsRaw: function () { return runs; }
    };
})();
