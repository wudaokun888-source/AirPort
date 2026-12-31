package com.airport.client

import android.content.Context
import android.content.res.Configuration

/** 主题：0 跟随系统 / 1 深色 / 2 浅色 */
object Theme {

    @Volatile
    var dark = true

    fun mode(ctx: Context): Int = Prefs.themeMode(ctx)

    fun apply(ctx: Context, mode: Int = mode(ctx)) {
        dark = when (mode) {
            1 -> true
            2 -> false
            else -> {
                val f = (ctx.resources.configuration.uiMode and Configuration.UI_MODE_NIGHT_MASK)
                f == Configuration.UI_MODE_NIGHT_YES
            }
        }
        // Liquid Glass 材质跟着深浅色换配方，透明度档位来自设置里的滑杆
        Glass.dark = dark
        Glass.level = Prefs.glassLevel(ctx)
    }

    fun label(mode: Int): String = when (mode) {
        1 -> "深色"
        2 -> "浅色"
        else -> "跟随系统"
    }
}
