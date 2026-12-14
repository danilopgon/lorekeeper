import { TestBed } from '@angular/core/testing';
import { ChatDrafts } from './chat-drafts.service';

describe('ChatDrafts', () => {
  let drafts: ChatDrafts;

  beforeEach(() => {
    drafts = TestBed.inject(ChatDrafts);
  });

  it('keeps one draft per campaign and thread, and one per campaign for a new conversation', () => {
    drafts.write('a', 't1', '¿Quién es Mirela?');
    drafts.write('a', undefined, '¿Y el puerto?');

    expect(drafts.read('a', 't1')).toBe('¿Quién es Mirela?');
    expect(drafts.read('a', undefined)).toBe('¿Y el puerto?');
    expect(drafts.read('a', 't2')).toBe('');
    expect(drafts.read('b', 't1')).toBe('');
    expect(drafts.read('b', undefined)).toBe('');
  });

  it('hands a new conversation over to its thread once', () => {
    drafts.write('a', undefined, '¿Quién es Mirela?');

    drafts.handOver('a', 't1', '¿Quién es Mirela?');

    expect(drafts.read('a', undefined)).toBe('');
    expect(drafts.read('a', 't1')).toBe('¿Quién es Mirela?');
    expect(drafts.takeHandedOver('b', 't1')).toBeUndefined();
    expect(drafts.takeHandedOver('a', 't1')).toBe('¿Quién es Mirela?');
    expect(drafts.takeHandedOver('a', 't1')).toBeUndefined();
  });
});
