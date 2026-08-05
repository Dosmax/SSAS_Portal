import { useEffect, useState } from 'react'
import { ApiError, getConnections, getModelMetadata, runReferenceQuery } from '../../api/client'
import type { ConnectionProfile, ModelMetadata, ReferenceQueryResult } from '../../api/types'

type RequestState = 'idle' | 'loading' | 'error'

// Phase 0 viability proof UI only (TASK-0001): confirms the browser can reach the API,
// list authorized connections, retrieve security-scoped metadata, and run the one fixed
// whitelisted reference query end to end. This is not the analysis workspace described
// in docs/architecture/FRONTEND.md; that is out of scope for this task.
export function ConnectionProof() {
  const [connections, setConnections] = useState<ConnectionProfile[]>([])
  const [connectionsState, setConnectionsState] = useState<RequestState>('loading')
  const [selectedId, setSelectedId] = useState<string>('')

  const [metadata, setMetadata] = useState<ModelMetadata | null>(null)
  const [metadataState, setMetadataState] = useState<RequestState>('idle')

  const [referenceResult, setReferenceResult] = useState<ReferenceQueryResult | null>(null)
  const [referenceState, setReferenceState] = useState<RequestState>('idle')

  const [statusMessage, setStatusMessage] = useState('')

  useEffect(() => {
    let cancelled = false

    getConnections()
      .then((result) => {
        if (cancelled) return
        setConnections(result)
        setConnectionsState('idle')
        if (result.length > 0) {
          setSelectedId(result[0].id)
        }
      })
      .catch((error: unknown) => {
        if (cancelled) return
        setConnectionsState('error')
        setStatusMessage(describeError(error))
      })

    return () => {
      cancelled = true
    }
  }, [])

  const handleLoadMetadata = () => {
    if (!selectedId) return
    setMetadataState('loading')
    setStatusMessage('Loading metadata…')

    getModelMetadata(selectedId)
      .then((result) => {
        setMetadata(result)
        setMetadataState('idle')
        setStatusMessage(`Metadata loaded: ${result.tables.length} visible table(s).`)
      })
      .catch((error: unknown) => {
        setMetadataState('error')
        setStatusMessage(describeError(error))
      })
  }

  const handleRunReferenceQuery = () => {
    if (!selectedId) return
    setReferenceState('loading')
    setStatusMessage('Running reference query…')

    runReferenceQuery(selectedId)
      .then((result) => {
        setReferenceResult(result)
        setReferenceState('idle')
        setStatusMessage(`Reference query returned ${result.rows.length} row(s).`)
      })
      .catch((error: unknown) => {
        setReferenceState('error')
        setStatusMessage(describeError(error))
      })
  }

  return (
    <main>
      <h1>SSAS Web Analysis Studio — Phase 0 connectivity proof</h1>

      <section aria-labelledby="connections-heading">
        <h2 id="connections-heading">Authorized connections</h2>
        {connectionsState === 'loading' && <p>Loading connections…</p>}
        {connectionsState === 'error' && <p role="alert">Could not load connections. {statusMessage}</p>}
        {connections.length > 0 && (
          <p>
            <label htmlFor="connection-select">Connection</label>{' '}
            <select
              id="connection-select"
              value={selectedId}
              onChange={(event) => setSelectedId(event.target.value)}
            >
              {connections.map((connection) => (
                <option key={connection.id} value={connection.id}>
                  {connection.displayName}
                </option>
              ))}
            </select>
          </p>
        )}
      </section>

      <section aria-labelledby="metadata-heading">
        <h2 id="metadata-heading">Metadata</h2>
        <button type="button" onClick={handleLoadMetadata} disabled={!selectedId || metadataState === 'loading'}>
          Load metadata
        </button>
        {metadata && (
          <table>
            <caption>
              Cube: {metadata.cubeName} (retrieved {metadata.retrievedAtUtc})
            </caption>
            <thead>
              <tr>
                <th scope="col">Table</th>
                <th scope="col">Visible</th>
                <th scope="col">Columns</th>
                <th scope="col">Measures</th>
              </tr>
            </thead>
            <tbody>
              {metadata.tables.map((table) => (
                <tr key={table.name}>
                  <th scope="row">{table.name}</th>
                  <td>{table.isVisible ? 'yes' : 'no'}</td>
                  <td>{table.columns.length}</td>
                  <td>{table.measures.length}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>

      <section aria-labelledby="reference-query-heading">
        <h2 id="reference-query-heading">Fixed reference query</h2>
        <button
          type="button"
          onClick={handleRunReferenceQuery}
          disabled={!selectedId || referenceState === 'loading'}
        >
          Run reference query
        </button>
        {referenceResult && (
          <table>
            <caption>Whitelisted server-defined DAX proof result</caption>
            <thead>
              <tr>
                {referenceResult.columnNames.map((name) => (
                  <th scope="col" key={name}>
                    {name}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {referenceResult.rows.map((row, rowIndex) => (
                // eslint-disable-next-line react/no-array-index-key
                <tr key={rowIndex}>
                  {row.map((value, cellIndex) => (
                    // eslint-disable-next-line react/no-array-index-key
                    <td key={cellIndex}>{String(value)}</td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>

      <p role="status" aria-live="polite">
        {statusMessage}
      </p>
    </main>
  )
}

function describeError(error: unknown): string {
  if (error instanceof ApiError) {
    const code = error.problem?.code ?? 'UNKNOWN'
    const correlationId = error.problem?.correlationId ?? 'n/a'
    return `${code} (correlation id: ${correlationId})`
  }
  return 'Unexpected client error.'
}
