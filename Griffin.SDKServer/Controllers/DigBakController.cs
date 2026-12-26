using System.IO;
using Microsoft.AspNetCore.Mvc;
using Griffin.SDKServer.Models;

namespace Griffin.SDKServer.Controllers
{
    [ApiController]
    [Route("/dig_bak")]
    public class DigBakController : ControllerBase
    {
        [HttpPost]
        public async Task<IResult> PostDigBak()
        {
            try
            {
                using StreamReader reader = new(Request.Body);
                string body = await reader.ReadToEndAsync();
                if (body.Length > 0)
                    Serilog.Log.Information("dig_bak body: {Body}", body.Length > 2000 ? body[..2000] : body);
            }
            catch (Exception)
            {
                // ignore
            }

            DigBakDto response = new()
            {
                Code = 0,
                Message = "OK",
                Data = new DigBakDto.DataDto
                {
                    Data = string.Empty,
                    Res = "success",
                },
            };

            return Results.Json(response);
        }
    }
}
