using BackEndTest.Models;
using BackEndTest.Service;
using Microsoft.AspNetCore.Mvc;

namespace BackEndTest.Controllers
{

    [ApiController]
    [Route("api/chats")]
    public class ChatController : ControllerBase
    {
        private readonly ChatQueueService _queueService;

        public ChatController(ChatQueueService queueService) => _queueService = queueService;

        [HttpPost("create")]
        public IActionResult CreateChat(bool isOfficeHours)
        {
            var chat = new ChatSession();
            var result = _queueService.EnqueueChat(chat, isOfficeHours);
            return Ok(new { chat.Id, result });
        }

        [HttpPost("{id}/poll")]
        public IActionResult PollChat(Guid id)
        {
            // Update polling. Try to update poll timestamp
            bool found = _queueService.UpdatePoll(id);

            if (!found)
            {
                // Chat might have expired, been inactive, or never existed
                return NotFound(new
                {
                    chatId = id,
                    message = "Chat not found or inactive.",
                    isActive = false
                });
            }

            // Chat found & timestamp refreshed successfully
            return Ok(new
            {
                chatId = id,
                message = "Poll received. Chat is active.",
                timestamp = DateTime.UtcNow
            });
        }
    }
}
