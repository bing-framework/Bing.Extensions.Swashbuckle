using System.Collections.Generic;
using Microsoft.AspNetCore.Mvc;

namespace Bing.Samples.ApiGroup.Controllers
{
    /// <summary>
    /// 值 控制器
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    public class ValuesController : ControllerBase
    {
        /// <summary>
        /// 获取列表
        /// </summary>
        [HttpGet(Name = "ListValues")]
        public ActionResult<IEnumerable<string>> Get()
        {
            return new string[] { "value1", "value2" };
        }

        /// <summary>
        /// 获取详情
        /// </summary>
        /// <param name="id">标识</param>
        [HttpGet("{id}", Name = "GetValue")]
        public ActionResult<string> Get(int id)
        {
            return "value";
        }

        /// <summary>
        /// 新增
        /// </summary>
        /// <param name="value">值</param>
        [HttpPost(Name = "CreateValue")]
        public void Post([FromBody] string value)
        {
        }

        /// <summary>
        /// 修改
        /// </summary>
        /// <param name="id">标识</param>
        /// <param name="value">值</param>
        [HttpPut("{id}", Name = "UpdateValue")]
        public void Put(int id, [FromBody] string value)
        {
        }

        /// <summary>
        /// 删除
        /// </summary>
        /// <param name="id">标识</param>
        [HttpDelete("{id}", Name = "DeleteValue")]
        public void Delete(int id)
        {
        }
    }
}
