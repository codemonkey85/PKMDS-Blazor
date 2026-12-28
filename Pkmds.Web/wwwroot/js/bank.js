// bank.js — IndexedDB-backed Pokemon Bank for PKMDS
// PKM bytes are stored as base64 strings to avoid binary limitations on some browsers.

const DB_NAME = "pkmds-bank";
const DB_VERSION = 1;
const STORE = "pokemon";

// Shared connection promise — reused across operations to avoid opening a new
// connection for every CRUD call and to ensure versionchange events can close
// the connection cleanly so future schema upgrades are not blocked.
let _dbPromise = null;

function openDb() {
    if (_dbPromise) return _dbPromise;

    _dbPromise = new Promise((resolve, reject) => {
        const request = indexedDB.open(DB_NAME, DB_VERSION);

        request.onupgradeneeded = (event) => {
            const db = event.target.result;
            const oldVersion = event.oldVersion;

            // v1: initial schema
            if (oldVersion < 1) {
                const store = db.createObjectStore(STORE, {keyPath: "id", autoIncrement: true});
                store.createIndex("species", "meta.species", {unique: false});
                store.createIndex("isShiny", "meta.isShiny", {unique: false});
                store.createIndex("tag", "meta.tag", {unique: false});
            }

            // Future versions: add migration steps here, e.g.:
            // if (oldVersion < 2) { ... }
        };

        request.onsuccess = (event) => {
            const db = event.target.result;

            // Reset when the DB is closed externally (e.g., browser clears storage).
            db.onclose = () => {
                _dbPromise = null;
            };

            // Allow other tabs to upgrade the schema without being blocked by
            // this open connection.
            db.onversionchange = () => {
                db.close();
                _dbPromise = null;
            };

            resolve(db);
        };

        request.onerror = (event) => {
            _dbPromise = null;
            reject(event.target.error);
        };
    });

    return _dbPromise;
}

// Tolerate either a JSON string (new trim-safe path) or an already-parsed object
// (legacy callers). Service-worker rollouts can briefly serve mismatched JS / DLL
// pairs across cache boundaries, so the JS side defends against either shape.
function parseMeta(value) {
    if (value == null) return {};
    return typeof value === 'string' ? JSON.parse(value) : value;
}

export async function addPokemon(bytesBase64, meta) {
    // C# passes meta as a JSON string so it can serialize via source-gen and avoid
    // Blazor's reflection-based JsonSerializer on the IJS boundary (trim-safe).
    // An older DLL may still pass an object; parseMeta handles both.
    meta = parseMeta(meta);
    const db = await openDb();
    return new Promise((resolve, reject) => {
        const tx = db.transaction(STORE, "readwrite");
        const store = tx.objectStore(STORE);
        const addedAt = new Date().toISOString();
        const request = store.add(newRow(bytesBase64, meta, addedAt));
        let newId;
        // Capture the auto-assigned ID from the request, but resolve only after
        // the transaction commits so callers observe durable state.
        request.onsuccess = (event) => {
            newId = event.target.result;
        };
        tx.oncomplete = () => resolve(newId);
        tx.onerror = (event) => reject(event.target.error);
        tx.onabort = (event) => reject(event.target.error ?? new Error("Transaction aborted"));
    });
}

// Bulk-insert all entries in a single readwrite transaction — much faster than
// calling addPokemon() in a loop when importing an entire save file.
export async function addRange(entries) {
    // See addPokemon() — C# pre-serializes the payload for trim-safe interop,
    // but tolerate the legacy array shape too for service-worker rollout safety.
    entries = parseMeta(entries);
    const db = await openDb();
    return new Promise((resolve, reject) => {
        const tx = db.transaction(STORE, "readwrite");
        const store = tx.objectStore(STORE);
        const addedAt = new Date().toISOString();
        for (const {bytesBase64, meta} of entries) {
            store.add(newRow(bytesBase64, meta, addedAt));
        }
        tx.oncomplete = () => resolve(entries.length);
        tx.onerror = (event) => reject(event.target.error);
        tx.onabort = (event) => reject(event.target.error ?? new Error("Transaction aborted"));
    });
}

// Internal helper — returns the raw entries array. Shared between getAllPokemon
// (legacy export, returns the array directly), getAllPokemonJson (stringifies for
// trim-safe IJS), and exportAll (builds a binary file payload directly from the
// array).
async function getAllEntries() {
    const db = await openDb();
    return new Promise((resolve, reject) => {
        const tx = db.transaction(STORE, "readonly");
        const store = tx.objectStore(STORE);
        const request = store.getAll();
        request.onsuccess = (event) => resolve(event.target.result);
        request.onerror = (event) => reject(event.target.error);
    });
}

// Legacy export — returns the raw entries array. Kept around so an older cached
// DLL that hasn't been updated yet still works during a service-worker rollout.
export async function getAllPokemon() {
    return (await getAllEntries()).map(original);
}

// Returns the entries serialized as a JSON string so the .NET side can deserialize
// via source-gen instead of Blazor's reflection-based JsonSerializer (which breaks
// under TrimMode=full — see #896). New code should call this; getAllPokemon stays
// for backward compatibility.
export async function getAllPokemonJson() {
    const entries = await getAllPokemon();
    return JSON.stringify(entries);
}

export async function deletePokemon(id) {
    const db = await openDb();
    return new Promise((resolve, reject) => {
        const tx = db.transaction(STORE, "readwrite");
        const store = tx.objectStore(STORE);
        store.delete(id);
        tx.oncomplete = () => resolve();
        tx.onerror = (event) => reject(event.target.error);
        tx.onabort = (event) => reject(event.target.error ?? new Error("Transaction aborted"));
    });
}

export async function clearAll() {
    const db = await openDb();
    return new Promise((resolve, reject) => {
        const tx = db.transaction(STORE, "readwrite");
        const store = tx.objectStore(STORE);
        store.clear();
        tx.oncomplete = () => resolve();
        tx.onerror = (event) => reject(event.target.error);
        tx.onabort = (event) => reject(event.target.error ?? new Error("Transaction aborted"));
    });
}

export async function exportAll() {
    const entries = await getAllPokemon();
    const json = JSON.stringify(entries);
    const encoder = new TextEncoder();
    // Return Uint8Array directly — .NET marshals this to byte[] without an extra
    // Array.from() copy, which halves the memory needed for large exports.
    return encoder.encode(json);
}

function isBankRecord(entry) {
    return entry !== null &&
        typeof entry === "object" &&
        !Array.isArray(entry) &&
        (Object.hasOwn(entry, "bytesBase64") || typeof entry.meta?.ext === "string" ||
            // Export All includes damaged rows. Keep a recognizable Bank
            // record even if both its payload and extension went missing.
            (Number.isSafeInteger(entry.id) && entry.id > 0 && typeof entry.meta?.sourceSave === "string"));
}

export async function importAll(jsonBytes) {
    const decoder = new TextDecoder();
    // Avoid an unnecessary copy when the interop payload is already a Uint8Array.
    const bytes = jsonBytes instanceof Uint8Array ? jsonBytes : new Uint8Array(jsonBytes);

    let entries;
    try {
        entries = JSON.parse(decoder.decode(bytes));
    } catch {
        throw new Error("Invalid bank import file: malformed JSON.");
    }

    if (!Array.isArray(entries)) {
        throw new Error("Invalid bank import file: expected an array of entries.");
    }

    // Restore recognizable Bank rows even when the current parser can't display them.
    // Reject unrelated JSON before writing anything instead of silently importing a subset.
    if (!entries.every(isBankRecord)) {
        throw new Error("Unrecognized Bank record. No entries were imported.");
    }

    const db = await openDb();
    return new Promise((resolve, reject) => {
        const tx = db.transaction(STORE, "readwrite");
        const store = tx.objectStore(STORE);

        for (const entry of entries) {
            // Strip the id so IndexedDB auto-assigns a new one (avoids conflicts).
            // Keep the existing timestamp fallback for older or hand-edited exports.
            const {id: _id, addedAt: rawAddedAt, ...rest} = entry;
            const addedAt = (typeof rawAddedAt === "string" && rawAddedAt.trim() !== "")
                ? rawAddedAt
                : new Date().toISOString();
            store.add({...rest, addedAt});
        }

        tx.oncomplete = () => resolve(entries.length);
        tx.onerror = (event) => reject(event.target.error);
        tx.onabort = (event) => reject(event.target.error ?? new Error("Transaction aborted"));
    });
}

// IDB v1 rows are immutable except for this disposable derived field. A Map
// survives structured cloning but cannot be supplied by a JSON import. Never
// replace a user field with the same name or include our Map in a backup.
const cacheKey = '_pkmdsSearch';
function original(row) {
    if (row[cacheKey] instanceof Map) delete row[cacheKey];
    return row;
}

// Detect stale cached data after payload, format or summary changes. This is
// a cheap change detector, not an integrity or authentication mechanism.
function stamp(row, fields) {
    const input = row.bytesBase64 + JSON.stringify([row.meta?.ext, ...fields]);
    let hash = 2166136261;
    for (let i = 0; i < input.length; i++) hash = Math.imul(hash ^ input.charCodeAt(i), 16777619);
    return hash;
}

function setSummary(row, fields) {
    if (Object.hasOwn(row, cacheKey) && !(row[cacheKey] instanceof Map)) return false;
    row[cacheKey] = new Map([['v1', fields], ['stamp', stamp(row, fields)]]);
    return true;
}

function newRow(bytesBase64, meta, addedAt) {
    const row = {bytesBase64, meta, addedAt};
    if (Number.isInteger(meta?.species) && typeof meta.nickname === 'string' &&
        typeof meta.isShiny === 'boolean' && typeof meta.ext === 'string') {
        setSummary(row, [meta.species, meta.nickname, meta.isShiny]);
    }
    return row;
}

function summarize(row) {
    const cache = row[cacheKey];
    const fields = cache instanceof Map && cache.get('v1');
    if (!Array.isArray(fields) || typeof row.bytesBase64 !== 'string' ||
        cache.get('stamp') !== stamp(row, fields)) return {id: row.id, needsRepair: true};
    const [species, nickname, isShiny] = fields;
    const {ext, tag, sourceSave} = row.meta;
    return {id: row.id, species, nickname, isShiny, ext, tag, sourceSave, addedAt: row.addedAt};
}

const encode = value => new TextEncoder().encode(JSON.stringify(value));

export async function readSummaries() {
    const start = performance.now();
    const rows = await getAllEntries();
    const readMs = performance.now() - start;
    return encode({readMs, rows: rows.map(summarize)});
}

// Requests are queued synchronously to keep the transaction alive in WebKit.
// A null slot means a concurrent deletion. A stored ID-only row is still unreadable.
// Old tabs still require a record with an ID for every requested position.
export async function readByIds(ids, distinguishMissing = false) {
    const db = await openDb();
    return new Promise((resolve, reject) => {
        const tx = db.transaction(STORE, 'readonly');
        const store = tx.objectStore(STORE);
        const requests = ids.map(id => store.get(id));
        tx.oncomplete = () => resolve(encode(requests.map((r, i) =>
            r.result === undefined ? (distinguishMissing ? null : {id: ids[i]}) : original(r.result))));
        tx.onabort = () => reject(tx.error ?? new Error('Bank read aborted'));
    });
}

// Each batch commits independently. Compare the source in the write
// transaction so a concurrent removal/change can never be undone.
export async function cacheSummaries(json) {
    const updates = JSON.parse(new TextDecoder().decode(json));
    const db = await openDb();
    return new Promise((resolve, reject) => {
        const tx = db.transaction(STORE, 'readwrite');
        const store = tx.objectStore(STORE);
        for (const update of updates) {
            const request = store.get(update.id);
            request.onsuccess = () => {
                const row = request.result;
                if (!row || row.bytesBase64 !== update.bytesBase64 || row.meta?.ext !== update.meta.ext) return;
                const {species, nickname, isShiny} = update.meta;
                if (setSummary(row, [species, nickname, isShiny])) store.put(row);
            };
        }
        tx.oncomplete = () => resolve();
        tx.onabort = () => reject(tx.error ?? new Error('Bank cache write aborted'));
    });
}
