/* FreeRTOS settings. The kernel runs as a simulator: each task is a thread of the host system. */
#pragma once

#include <stdio.h>
#include <stdlib.h>

#define configTICK_RATE_HZ 1000
#define configTICK_TYPE_WIDTH_IN_BITS TICK_TYPE_WIDTH_32_BITS
#define configUSE_PREEMPTION 1
#define configUSE_TIME_SLICING 1
#define configMAX_PRIORITIES 5
#define configMAX_TASK_NAME_LEN 12
#define configMINIMAL_STACK_SIZE 8192
#define configSTACK_DEPTH_TYPE uint32_t

/* Every task, mutex and timer is allocated at compile time, so nothing can run out of memory later. */
#define configSUPPORT_STATIC_ALLOCATION 1
#define configSUPPORT_DYNAMIC_ALLOCATION 0
#define configKERNEL_PROVIDED_STATIC_MEMORY 1

#define configUSE_MUTEXES 1
#define configUSE_TIMERS 1
#define configTIMER_TASK_PRIORITY (configMAX_PRIORITIES - 1)
#define configTIMER_QUEUE_LENGTH 4
#define configTIMER_TASK_STACK_DEPTH configMINIMAL_STACK_SIZE

#define configUSE_IDLE_HOOK 0
#define configUSE_TICK_HOOK 0
#define configUSE_PORT_OPTIMISED_TASK_SELECTION 0
#define configCHECK_FOR_STACK_OVERFLOW 0

#define INCLUDE_vTaskDelay 1
#define INCLUDE_xTaskDelayUntil 1

#define configASSERT(condition)                                                    \
    if (!(condition)) {                                                            \
        fprintf(stderr, "FreeRTOS assertion failed: %s:%d\n", __FILE__, __LINE__); \
        abort();                                                                   \
    }
