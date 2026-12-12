import assert from 'node:assert/strict';
import { ApiClient } from '../../artifacts/fluentvalidation/sdk/typescript/v1';

async function main() {
    const client = new ApiClient(process.argv[2], { fetch: (url, init) => {
        const headers = new Headers(init?.headers);
        headers.set('Authorization', 'Bearer demo-token');
        return fetch(url, { ...init, headers, signal: AbortSignal.timeout(15000) });
    }});
    const created = await client.createDemo({ name: 'SDK Create', quantity: 2, price: 12.5 });
    assert.equal(created.name, 'SDK Create');
    assert.equal(created.quantity, 2);
    const updated = await client.updateDemo({ name: 'SDK Update', quantity: 0, price: 0 });
    assert.equal(updated.name, 'SDK Update');
    await assert.rejects(() => client.createDemo({ name: 'x', quantity: 0, price: 0 }),
        (error: any) => error.status === 400);
    const upload = await client.uploadDemo({ data: new Blob(['sdk-upload'], { type: 'text/plain' }), fileName: 'sdk.txt' }, 'SDK note');
    assert.equal(upload.fileName, 'sdk.txt');
    assert.equal(upload.length, 10);
    assert.equal(upload.note, 'SDK note');
    console.log('FV_SDK_HTTP_PASS: TypeScript Create, Update RuleSet, invalid 400 and multipart upload.');
}
main().catch(error => { console.error(error); process.exitCode = 1; });
