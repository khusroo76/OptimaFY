import { api, v1Request } from '@/services/http';
import type {
  CheckDefinitionRow,
  CheckPackageRow,
  CountryLookup,
  CurrencyLookup,
  V1Page,
  WorkflowDefinition,
  WorkflowVersionDetail,
} from '@/types/api';

/** `POST /api/v1/core/workflow-definitions` — a draft header; versions are appended separately. */
export interface CreateWorkflowBody {
  definitionId: string;
  workflowName: string;
  description?: string | null;
}

/**
 * The global design catalogues and the reference masters (FR-CL-13, and the reads behind the
 * check/pricing pickers). These routes belong to Wave 4's screens too; Wave 3 uses them through the
 * shared lookup components so `/configuration/workflows` can lift them without a rewrite.
 */
export const catalogueApi = {
  /** The workflow lookup cards (`workflows.read`). */
  workflowDefinitions: (params: { search?: string; status?: string; pageNumber?: number; pageSize?: number } = {}) =>
    v1Request<V1Page<WorkflowDefinition>>(api.get('/api/v1/core/workflow-definitions', { params })),

  createWorkflowDefinition: (body: CreateWorkflowBody) =>
    v1Request<WorkflowDefinition>(api.post('/api/v1/core/workflow-definitions', body)),

  /** Appends an immutable version to a definition (`workflows.write`). */
  publishWorkflowVersion: (definitionId: string, workflowJson: string) =>
    v1Request<WorkflowVersionDetail>(
      api.post(`/api/v1/core/workflow-definitions/${encodeURIComponent(definitionId)}/versions`, { workflowJson }),
    ),

  workflowVersion: (definitionId: string, version: number) =>
    v1Request<WorkflowVersionDetail>(
      api.get(`/api/v1/core/workflow-definitions/${encodeURIComponent(definitionId)}/versions/${version}`),
    ),

  retireWorkflowDefinition: (definitionId: string) =>
    v1Request<WorkflowDefinition>(
      api.post(`/api/v1/core/workflow-definitions/${encodeURIComponent(definitionId)}/retire`),
    ),

  /** The check catalogue (`checks.read`) — the wizard's step 3 picker. */
  checkDefinitions: (params: { search?: string; status?: string; pageNumber?: number; pageSize?: number } = {}) =>
    v1Request<V1Page<CheckDefinitionRow>>(api.get('/api/v1/core/check-definitions', { params })),

  /** The package catalogue (`checks.read`) — the adopt picker on the packages tab. */
  checkPackages: (params: { search?: string; status?: string; pageNumber?: number; pageSize?: number } = {}) =>
    v1Request<V1Page<CheckPackageRow>>(api.get('/api/v1/core/check-packages', { params })),

  /** Countries (`lookups.read`). */
  countries: (includeInactive = false) =>
    v1Request<CountryLookup[]>(api.get('/api/v1/core/lookups/countries', { params: { includeInactive } })),

  /** Currencies with their decimal places (`lookups.read`). */
  currencies: (includeInactive = false) =>
    v1Request<CurrencyLookup[]>(api.get('/api/v1/core/lookups/currencies', { params: { includeInactive } })),
};
