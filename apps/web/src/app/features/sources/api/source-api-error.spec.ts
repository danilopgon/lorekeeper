import { HttpErrorResponse } from '@angular/common/http';
import { sourceErrorMessage, toSourceApiError } from './source-api-error';

describe('toSourceApiError', () => {
  it('maps field codes to their field', () => {
    expect(toSourceApiError(problem(400, 'source_too_large'))).toEqual({
      kind: 'fieldError',
      code: 'source_too_large',
      field: 'content',
    });
  });

  it('maps conflicts and missing sources', () => {
    expect(toSourceApiError(problem(409, 'source_processing')).kind).toBe('conflict');
    expect(toSourceApiError(problem(404, 'source_not_found')).kind).toBe('notFound');
  });

  it('maps a lost connection and an oversized body', () => {
    expect(toSourceApiError(new HttpErrorResponse({ status: 0 })).code).toBe('network_error');
    expect(toSourceApiError(new HttpErrorResponse({ status: 413 })).code).toBe('payload_too_large');
  });

  it('passes an already mapped error through unchanged', () => {
    const mapped = toSourceApiError(problem(400, 'source_title_invalid'));
    expect(toSourceApiError(mapped)).toBe(mapped);
  });

  it('has Spanish copy for unknown codes', () => {
    expect(sourceErrorMessage('something_new')).toBe('Algo ha fallado. Vuelve a intentarlo.');
  });
});

function problem(status: number, code: string): HttpErrorResponse {
  return new HttpErrorResponse({ status, error: { status, code } });
}
