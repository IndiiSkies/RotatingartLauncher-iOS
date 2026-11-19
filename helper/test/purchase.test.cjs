const test=require('node:test');
const assert=require('node:assert/strict');
const {verifyKey,PurchaseSession,PRODUCT_ID}=require('../src/purchase.cjs');
const key='TEST-ONLY-1234567890';
function request(purchase,success=true,status=200){return async()=>new Response(JSON.stringify({success,purchase}),{status});}
test('verification uses the exact product and does not consume activations or return purchase data',async()=>{
  const result=await verifyKey(key,{request:async(url,options)=>{
    assert.equal(url,'https://api.gumroad.com/v2/licenses/verify');assert.equal(options.method,'POST');
    assert.equal(options.body.get('product_id'),PRODUCT_ID);assert.equal(options.body.get('increment_uses_count'),'false');
    assert.equal(options.body.get('license_key'),key);
    return new Response(JSON.stringify({success:true,purchase:{product_id:PRODUCT_ID,email:'private@example.test',license_key:key}}));
  }});
  assert.deepEqual(result,{verified:true});
});
test('invalid product, refunded, charged-back, disputed and expired purchases fail closed',async()=>{
  for(const p of [{product_id:'other'}, {refunded:true},{chargebacked:true},{disputed:true},
    {subscription_ended_at:'2020-01-01'}, {subscription_failed_at:'2020-01-01'}, {subscription_cancelled_at:'invalid'}])
    await assert.rejects(()=>verifyKey(key,{request:request({product_id:PRODUCT_ID,...p})}));
  await assert.rejects(()=>verifyKey(key,{request:request(null,false,404)}),/not valid/);
});
test('network failures do not disclose response details or unlock access',async()=>{
  const session=new PurchaseSession();assert.throws(()=>session.require(),/Verify/);
  await assert.rejects(()=>session.verify(key,{request:async()=>{throw Error(key);}}),e=>!e.message.includes(key));
  assert.equal(session.state().verified,false);
  await session.verify(key,{request:request({product_id:PRODUCT_ID})});session.require();
  await assert.rejects(()=>session.verify(key,{request:request(null,false,404)}));
  assert.throws(()=>session.require(),/Verify/);
});
